# Tests parts of the app without showing a window: updating next to another open copy, and two servers with the same name.
#   powershell -ExecutionPolicy Bypass -File tests\code-test.ps1        exit code 0 = all passed
param([string]$Exe, [string]$Picture)   # a built app, otherwise it builds one. A path for a picture of the window's top
$ErrorActionPreference = 'Stop'; $box = Join-Path $env:TEMP "code-test-$PID"; [void](New-Item -ItemType Directory $box); $bad = 0
function Expect($what, $got, $want) { $ok = "$got" -ceq "$want"; if (-not $ok) { $script:bad++ }; "$(if ($ok) { 'pass' } else { "FAIL (got '$got')" }) $what" }
function Save-Picture($c, $w, $h, $file, $back) {
  $size = New-Object Windows.Size $w, $h; $c.Measure($size); $c.Arrange((New-Object Windows.Rect $size)); $c.UpdateLayout()
  $r = New-Object Windows.Media.Imaging.RenderTargetBitmap $w, $h, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
  if ($back) { $v = New-Object Windows.Media.DrawingVisual; $x = $v.RenderOpen(); $x.DrawRectangle($back, $null, (New-Object Windows.Rect $size)); $x.Close(); $r.Render($v) }
  $r.Render($c); $e = New-Object Windows.Media.Imaging.PngBitmapEncoder; $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($r)); $f = [IO.File]::Create($file); $e.Save($f); $f.Close()
}
try {
  if (-not $Exe) { $Exe = "$box\DBSM.exe"; [void](& "$(Split-Path $PSScriptRoot)\build.ps1" -Out $Exe -From 'http://127.0.0.1:9/{0}') }
  Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
  $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Exe)); $app = $asm.GetType('Program'); $any = [Reflection.BindingFlags]'Static, Instance, Public, NonPublic'
  $me = "$box\app.exe"; 'the new version' | Set-Content $me; 'the last version' | Set-Content "$me.old"; $app.GetField('Exe', $any).SetValue($null, $me); $held = [IO.File]::Open("$me.old", 'Open', 'Read', 'None')   # as while another copy runs
  $sum = (Get-FileHash $me -Algorithm SHA256).Hash.ToLower()
  Expect 'another copy already updated the file: fine' $(try { [void]$app.GetMethod('Install', $any).Invoke($null, @(5, $sum)); 'ok' } catch { "$_" }) 'ok'
  Expect 'otherwise it is downloaded' $(try { [void]$app.GetMethod('Install', $any).Invoke($null, @(5, ('0' * 64))); 'ok' } catch { 'tried' }) 'tried'; $held.Close()

  $code = 'DBS1.' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('{"u":"https://panel.example.com","i":"i","s":"s"}'))
  $p = [Activator]::CreateInstance($app, $true); $server = $asm.GetType('Server'); $list = $app.GetField('servers', $any).GetValue($p); $ids = "$([guid]::NewGuid())", "$([guid]::NewGuid())"
  foreach ($id in $ids) { $s = [Activator]::CreateInstance($server, $true); $server.GetField('Id', $any).SetValue($s, $id); $server.GetField('Name', $any).SetValue($s, 'Same name'); [void]$list.GetType().GetMethod('Add').Invoke($list, @(, $s)) }
  $see = { "$($app.GetField('win', $any).GetValue($p).FindName('PanelBtn').Visibility)" }; $app.GetField('panel', $any).SetValue($p, $asm.GetType('Panel').GetMethod('Parse', $any).Invoke($null, @($code, 'token')))
  [void]$app.GetMethod('ShowHome', $any).Invoke($p, @()); Expect 'the panel button opens the address of the code' "$(& $see) $($asm.GetType('Panel').GetProperty('Url', $any).GetValue($app.GetField('panel', $any).GetValue($p)))" 'Visible https://panel.example.com'
  if ($Picture) { Save-Picture $app.GetField('win', $any).GetValue($p).Content 960 300 $Picture }
  [void]$app.GetMethod('ShowKeys', $any).Invoke($p, @('')); Expect 'without keys there is no panel button' (& $see) 'Collapsed'
  # A made-up panel, only to see which server is asked for.
  $web = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0; $web.Start(); $panel = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($asm.GetType('Panel'))
  foreach ($f in $asm.GetType('Panel').GetFields($any) | Where-Object { $_.FieldType -eq [string] -and -not $_.IsLiteral }) { $f.SetValue($panel, 'x') }; $asm.GetType('Panel').GetField('url', $any).SetValue($panel, "http://127.0.0.1:$($web.LocalEndpoint.Port)"); $app.GetField('panel', $any).SetValue($p, $panel)
  [void]$app.GetMethod('Power', $any).Invoke($p, @('gone', 'start')); Start-Sleep -Milliseconds 300; Expect 'a server that is gone: nothing is asked' $web.Pending() 'False'
  [void]$app.GetMethod('Power', $any).Invoke($p, @($ids[1], 'start')); for ($i = 0; $i -lt 50 -and -not $web.Pending(); $i++) { Start-Sleep -Milliseconds 100 }
  $line = if ($web.Pending()) { $c = $web.AcceptTcpClient(); (New-Object IO.StreamReader $c.GetStream()).ReadLine(); $c.Close() }; Expect 'two servers with one name: the pressed one starts' $line "POST /api/shards/$($ids[1])/start HTTP/1.1"
  # Creating a server. The made-up AMP keeps what it was asked, and answers with $about for the game.
  function Serve($answers, [scriptblock]$do) {
    $ps = [PowerShell]::Create(); [void]$ps.AddScript({ param($web, $answers) foreach ($a in $answers) { $c = $web.AcceptTcpClient(); $r = New-Object IO.StreamReader $c.GetStream(); $line = $r.ReadLine(); $n = 0
      while (($h = $r.ReadLine())) { if ($h -match '^Content-Length: (\d+)') { $n = [int]$Matches[1] }; if ($h -match '^Expect:') { $b = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 100 Continue`r`n`r`n"); $c.GetStream().Write($b, 0, $b.Length) } }
      $body = New-Object char[] $n; for ($i = 0; $i -lt $n;) { $i += $r.Read($body, $i, $n - $i) }; "$line $(-join $body)"
      $b = [Text.Encoding]::UTF8.GetBytes("HTTP/1.1 $(if ($a -match '^\d{3}$') { $a } else { 200 }) OK`r`nContent-Type: application/json`r`nContent-Length: $($a.Length)`r`nConnection: close`r`n`r`n$a"); $c.GetStream().Write($b, 0, $b.Length); $c.Close() } }).AddArgument($web).AddArgument($answers)
    $run = $ps.BeginInvoke(); $script:said = try { & $do; 'ok' } catch { $_.Exception.GetBaseException().Message }; if ($run.AsyncWaitHandle.WaitOne(5000)) { $ps.EndInvoke($run) }
  }
  while ($web.Pending()) { $web.AcceptTcpClient().Close() }
  $make = { [void]$asm.GetType('Panel').GetMethod('Create', $any).Invoke($panel, @('terraria', 'My World')) }
  $got = @(Serve @('{"steamLoginPlatforms":0,"metadata":{"os":3,"containerPolicy":6}}', '{}') $make)
  Expect 'a new server: AMP gets the game and the name, and starts it' "$said|$($got -join '|')" 'ok|GET /api/templates/terraria HTTP/1.1 |POST /api/shards HTTP/1.1 {"templateSlug":"terraria","displayName":"My World","description":"","spireId":null,"startNow":true,"startOnBoot":false}'
  $paid = '{"steamLoginPlatforms":1,"metadata":{"os":3,"containerPolicy":6}}'; $other = '{"id":"no","kind":"Smtp","visibility":"Public","mine":true},{"id":"no","kind":"SteamCmd","visibility":"Private","mine":false}'
  $got = @(Serve @($paid, "[$other]") $make); Expect 'a game that must be owned on Steam, without an account: not created' "$($said -like 'This game can only be downloaded with a Steam account*') $($got.Count)" 'True 2'
  $public = '{"id":"public","kind":"SteamCmd","visibility":"Public","mine":false}'; $got = @(Serve @($paid, "[$other,$public]", '{}') $make); Expect 'with the public account of the owner it is' "$said $($got[2] -like '*"credentialId":"public"*')" 'ok True'
  $got = @(Serve @($paid, "[$public,{`"id`":`"own`",`"kind`":`"SteamCmd`",`"visibility`":`"Private`",`"mine`":true}]", '{}') $make); Expect 'an own account goes first' "$said $($got[2] -like '*"credentialId":"own"*')" 'ok True'
  foreach ($about in '"os":2,"containerPolicy":6', '"os":3,"containerPolicy":96') { $got = @(Serve @(, "{`"steamLoginPlatforms`":0,`"metadata`":{$about}}") $make); Expect "nor one that cannot run on Windows ($about)" "$($said -like 'This game does not run*') $($got.Count)" 'True 1' }

  $panel.GetType().GetField('key', $any).SetValue($panel, ''); [void]$app.GetMethod('ShowHome', $any).Invoke($p, @()); $look = { "$($app.GetField('win', $any).GetValue($p).FindName('MakeBtn').Visibility)" }; $one = & $look
  $panel.GetType().GetField('key', $any).SetValue($panel, 'k'); [void]$app.GetMethod('ShowHome', $any).Invoke($p, @()); Expect 'only a second-level code has the button' "$one $(& $look)" 'Collapsed Visible'
  $script:made = ''; $ask = { param($g, $n) $script:made = "$($g[1]) $n" } -as [type]::GetType('System.Action`2').MakeGenericType([string[]], [string])
  $d = $app.GetMethod('AskServer', $any).Invoke($p, @(, $ask)); $find = $d.FindName('Find'); $name = $d.FindName('Title'); $go = $d.FindName('Go'); $all = $d.FindName('Games').Items.Count
  Expect 'the window lists the games, and nothing is chosen yet' "$($all -gt 200) $($go.IsEnabled)" 'True False'
  $find.Text = 'terraria'; Expect 'typing finds the game and suggests its name' "$($d.FindName('Games').SelectedItem[1]) $($name.Text) $($go.IsEnabled)" 'terraria Terraria True'
  $name.Text = 'same NAME'; Expect 'a name that is there already is refused' "$($go.IsEnabled) $($d.FindName('Hint').Text)" 'False There is a server with this name already.'
  foreach ($no in '', '  ', '-x', "a$([char]0x0416)", "a`"b") { $name.Text = $no; if ($go.IsEnabled) { Expect "the name '$no' is refused" 'allowed' 'refused' } }
  $name.Text = ' My World '; $find.Text = 'valheim'; Expect 'an own name stays when the game changes' "$($d.FindName('Games').SelectedItem[1])|$($name.Text)" 'valheim| My World '
  if ($Picture) { Save-Picture $d.Content 480 560 ($Picture -replace '\.png$', '-new.png') $d.Background }
  $find.Text = ''; $games = $d.FindName('Games'); $size = New-Object Windows.Size 480, 560; $d.Content.Measure($size); $d.Content.Arrange((New-Object Windows.Rect $size)); $d.Content.UpdateLayout()
  $at = $games.ItemContainerGenerator.ContainerFromIndex(2); while ($at -isnot [Windows.Controls.TextBlock]) { $at = [Windows.Media.VisualTreeHelper]::GetChild($at, 0) }
  $click = New-Object Windows.Input.MouseButtonEventArgs ([Windows.Input.Mouse]::PrimaryDevice), 0, 'Left'; $click.RoutedEvent = [Windows.UIElement]::PreviewMouseUpEvent; $at.RaiseEvent($click)
  Expect 'a click on a game chooses it' "$($games.SelectedIndex) $($go.IsEnabled)" '2 True'
  $find.Text = 'no such game'; Expect 'nothing found: nothing to create' "$($go.IsEnabled) $($d.FindName('None').Visibility)" 'False Visible'; $find.Text = 'valheim'
  $go.RaiseEvent((New-Object Windows.RoutedEventArgs ([Windows.Controls.Primitives.ButtonBase]::ClickEvent))); Expect 'the button gives the game and the name' $made 'valheim My World'
  $s = $list[0]; foreach ($x in @(100, 'Updating...'), @(110, 'Waiting for you in AMP')) { $server.GetField('Status', $any).SetValue($s, $x[0]); Expect "status $($x[0])" $app.GetMethod('Look', $any).Invoke($p, @($s, $null)) $x[1] }

  # Is the PC on, and turning it on.
  $win = $app.GetField('win', $any).GetValue($p); $now = { "$($win.FindName('State').Text)|$($win.FindName('Note').Text)|$(@('OffCard', 'WakeBtn' | ForEach-Object { $win.FindName($_).Visibility }) -join ' ')" }
  $read = { try { [void]$asm.GetType('Panel').GetMethod('Servers', $any).Invoke($panel, @()) } catch { $script:why = $_.Exception.GetBaseException() }; throw $why }; $tell = { [void]$app.GetMethod('NoServers', $any).Invoke($p, @(, $why)) }
  [void](Serve @(, '530') $read); & $tell; Expect 'the PC is off: says so, with the button' (& $now) 'PC is off||Visible Visible'
  if ($Picture) { $win.FindName('WakeNote').Text = 'The request is on its way. The PC needs a few minutes to start, and then this page shows the servers by itself. If nothing happens, try again.'; $win.FindName('WakeNote').Visibility = 'Visible'; Save-Picture $win.Content 960 420 ($Picture -replace '\.png$', '-off.png') }
  $panel.GetType().GetField('key', $any).SetValue($panel, ''); & $tell; Expect 'a normal code gets no button' (& $now) 'PC is off||Visible Collapsed'; $panel.GetType().GetField('key', $any).SetValue($panel, 'k')
  [void](Serve @(, '502') $read); & $tell; Expect 'the PC is on, but AMP is not' (& $now) 'PC is on|The server PC is on, but AMP does not answer. It may still be starting.|Collapsed Visible'
  [void](Serve @(, '500') $read); & $tell; Expect 'another error is not taken for a PC that is off' ((& $now) -like 'Problem|*|Collapsed*') 'True'
  $wake = { $script:text = $asm.GetType('Panel').GetMethod('Wake', $any).Invoke($panel, @()) }
  foreach ($x in @('{"seen":5}', 'The request is on its way.*'), @('{"seen":null}', 'The request is waiting, but the router*'), @('{"seen":500}', 'The request is waiting, but the router*'), @('{"on":true}', 'The PC is on already.*')) { $got = @(Serve @(, $x[0]) $wake); Expect "turn on PC, answer $($x[0])" "$said $($text -like $x[1]) $($got[0])" 'ok True POST /wake HTTP/1.1 ' }
  [void](Serve @(, '401') $wake); Expect 'a code that may not' ($said -like 'Your access code may not turn on the PC.*') 'True'; [void](Serve @(, '503') $wake); Expect 'Cloudflare is down' ($said -like 'The service behind this app does not answer*') 'True'
  $h = New-Object Security.Cryptography.SHA256Managed; Expect 'the key is the one the server PC makes' ((-join ($h.ComputeHash([Text.Encoding]::UTF8.GetBytes($asm.GetType('Panel').GetProperty('WakeKey', $any).GetValue($panel))) | ForEach-Object { $_.ToString('x2') }))) '86de2f9d9cbecf2d975dd5e963507d6ecab71b2137177d8f55fec16aa1fd4568'
  $n = $app.GetMethod('News', $any).Invoke($p, @()); $rows = $n.FindName('Rows').Children; Expect 'what is new: every version, newest first' "$(@($rows | Where-Object { $_.Text -like 'Version *' }).Count) $($rows[0].Text)" "$([IO.File]::ReadAllText("$(Split-Path $PSScriptRoot)\version.txt").Trim()) Version $([IO.File]::ReadAllText("$(Split-Path $PSScriptRoot)\version.txt").Trim())"
  Expect 'and every change in it' @($rows | Where-Object Child | ForEach-Object { $_.Child.Children } | Where-Object { $_.FontSize -eq 13 }).Count ([regex]::Matches([IO.File]::ReadAllText("$(Split-Path $PSScriptRoot)\CHANGELOG.md"), '(?m)^- ').Count)
  if ($Picture) { Save-Picture $n.Content 640 660 ($Picture -replace '\.png$', '-news.png') $n.Background }
} finally { if ($held) { $held.Close() }; if ($web) { $web.Stop() }; Remove-Item $box -Recurse -Force -ErrorAction SilentlyContinue }
"failures: $bad"; [Environment]::Exit([int]($bad -gt 0))
