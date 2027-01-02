# Builds the app, opens it against a made-up panel and presses its buttons. Touches nothing real.
#   powershell -ExecutionPolicy Bypass -File tests\remote-test.ps1 [-Shot picture.png]        needs Python; exit code 0 = all passed
param([string]$Shot)
$ErrorActionPreference = 'Stop'; Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
$app = Split-Path $PSScriptRoot; $box = Join-Path $env:TEMP "remote-test-$PID"; [void](New-Item -ItemType Directory $box); $log = "$box\log.txt"; [IO.File]::WriteAllText($log, '')
$script:bad = 0; $A = [Windows.Automation.AutomationElement]; $p = $fake = $null
function Find($prop, $value) { $root.FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition $prop, $value)) }
function El($id) { Find $A::AutomationIdProperty $id }
function Name($id) { $e = El $id; if ($e) { $e.Current.Name } }
# Waits for the button: the list is built again when something changes.
function Press([scriptblock]$find) { for ($n = 0; $n -lt 80 -and -not ($e = & $find); $n++) { Start-Sleep -Milliseconds 100 }; $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Button($in, $text) { if ($in) { $in.FindFirst('Descendants', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $text), (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Button)))) } }
function Count($text) { $root.FindAll('Descendants', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $text), (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Button)))).Count }
function Dialog { Find $A::ControlTypeProperty ([Windows.Automation.ControlType]::Window) }
function Answer($text) {
  for ($n = 0; $n -lt 50 -and -not (Dialog); $n++) { Start-Sleep -Milliseconds 100 }
  for ($n = 0; $n -lt 50 -and -not (Button (Dialog) $text); $n++) { Start-Sleep -Milliseconds 100 }
  $script:asked = @((Dialog).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' '; Press { Button (Dialog) $text }
}
function Expect($what, [scriptblock]$get, $want, $seconds = 8) {
  $end = (Get-Date).AddSeconds($seconds); do { $got = try { "$(& $get)" } catch { "$_" }; if ($got -like $want) { break }; Start-Sleep -Milliseconds 100 } while ((Get-Date) -lt $end)
  $ok = $got -like $want; if (-not $ok) { $script:bad++ }; "$(if ($ok) { 'pass' } else { "FAIL (got '$got'$(try { ", window $($root.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState)" } catch { }))" }) $what"
}
function Open-App { $script:p = Start-Process "$box\app.exe" -PassThru; for ($n = 0; $n -lt 100 -and $p.MainWindowHandle -eq [IntPtr]::Zero; $n++) { Start-Sleep -Milliseconds 100; $p.Refresh() }; $script:root = $A::FromHandle($p.MainWindowHandle); Hide-App }
# Out of sight: the app does not read while it is minimized, so somebody who tidies the screen would make the test fail.
function Hide-App { $root.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern).Move(-4000, 100) }
function Set-Mode($m) { [void](Invoke-RestMethod "$url/mode/$m") }
function Paste($code, $token = 'amp') { foreach ($b in @('CodeBox', $code), @('TokenBox', $token)) { (El $b[0]).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($b[1]) }; Press { El 'KeySave' } }
function New-Key($h) { 'DBS1.' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($h | ConvertTo-Json -Compress))) }
$l = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0; $l.Start(); $port = $l.LocalEndpoint.Port; $l.Stop(); $url = "http://127.0.0.1:$port"
try {
  & "$app\build.ps1" -Out "$box\app.exe" -From "$url/release/{0}"; [IO.File]::WriteAllBytes("$box\new.exe", ([IO.File]::ReadAllBytes("$box\app.exe") + 1))   # one byte more is still the same program
  $fake = Start-Process python "`"$PSScriptRoot\fake-panel.py`" $port `"$log`" `"$box\new.exe`"" -WindowStyle Hidden -PassThru; for ($n = 0; $n -lt 50; $n++) { try { Set-Mode 'on'; break } catch { Start-Sleep -Milliseconds 100 } }
  $env:LOCALAPPDATA = "$box\local"; $file = "$box\local\DaBudeSmurtServers\key.dat"; $good = New-Key @{ u = $url; i = 'id'; s = 'secret' }
  Open-App; Expect 'first start asks for a key' { [bool](El 'CodeBox') } 'True'
  Paste 'hello'; Expect 'something else is refused' { Name 'KeyNote' } '*starts with DBS1.'; Paste 'DBS1.abc'; Expect 'half a code is refused' { Name 'KeyNote' } '*not complete*'; Paste $good ' '; Expect 'the token is asked for' { Name 'KeyNote' } 'Paste your AMP token too*'
  Paste (New-Key @{ u = 'http://example.com'; i = 'id'; s = 'secret' }); Expect 'an address without encryption is refused' { Name 'KeyNote' } '*not safe*'
  $wrong = New-Key @{ u = $url; i = 'id'; s = 'wrong' }; Paste $wrong; Answer 'Cancel'; Expect 'a new address asks first, and cancel sends nothing' { "$asked|$(Name 'KeyNote')|$((El 'KeySave').Current.IsEnabled)" } '*Send your keys to 127.0.0.1?*||True'
  Paste $wrong; Answer 'Send keys'; Expect 'Cloudflare refuses' { Name 'KeyNote' } 'The access code does not work*'
  Paste (New-Key @{ u = $url; i = 'dead'; s = 'secret' }); Expect 'a code that was taken back is not blamed on the token' { "$(Name 'KeyNote') $((El 'KeySave').Current.IsEnabled)" } 'The access code does not work* True'
  Paste $good 'wrong'; Expect 'AMP refuses' { "$(Name 'KeyNote') $((El 'KeySave').Current.IsEnabled)" } 'AMP does not accept your token* True'
  Expect 'nothing was saved, keys went nowhere else' { "$(Test-Path $file) $([IO.File]::ReadAllText($log) -match 'LEAK')" } 'False False'
  Paste $good; Expect 'connected' { Name 'Note' } '1 of 3 running'
  Expect 'the numbers' { @('ATM10', "My Game $([char]0x0416)", '1 of 10', '8.7 GB', '2%', '2 spikes', 'longest 14.3 s', 'Online: Alex', 'TCP 25567', 'Suspended' | Where-Object { Find $A::NameProperty $_ }).Count } '10'
  Expect 'one Start button: none for a suspended server' { Count 'Start' } '1'
  Expect 'the music card' { "$(Name 'MusicTitle'), $(Name 'MusicState'), $(Name 'MusicNext'), $([bool](El 'NewVersion'))" } 'Bad Boys, Playing, 3 songs queued, False'
  Expect 'the key is saved encrypted' { $t = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($file)); "$($t.Length -gt 100) $($t -match 'DBS1|amp')" } 'True False'
  if ($Shot) {
    Add-Type -Namespace T -Name W -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);'
    $r = $root.Current.BoundingRectangle; $b = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [void][T.W]::PrintWindow($p.MainWindowHandle, $dc, 2); $g.ReleaseHdc($dc); $b.Save($Shot)
  }
  Expect 'nor create servers' { [bool](El 'MakeBtn') } 'False'
  Expect 'a normal code cannot change addresses' { "$([bool](Find $A::NameProperty 'atm10.x.test')) $([bool](Button $root 'Add address'))" } 'True False'
  Press { Button $root 'Stop' }; Answer 'Cancel'; Expect 'stop asks, and names the players' { $asked } '*Stop ATM10?*Playing now: Alex. They will be disconnected.*'; Expect 'cancel sends nothing' { [IO.File]::ReadAllText($log) } ''
  Press { Button $root 'Restart' }; Answer 'Restart now'; Expect 'restart' { [IO.File]::ReadAllText($log) } 'restart 1*'; Expect 'says so' { [bool](Find $A::NameProperty 'Restarting...') } 'True'
  Press { Button $root 'Start' }; Expect 'start needs no question' { [IO.File]::ReadAllText($log) } '*start 2*'; Expect 'both run' { Name 'Note' } '2 of 3 running' 25
  Press { Button $root 'Stop' }; Answer 'Stop now'; Expect 'why it stopped' { [bool](Find $A::NameProperty 'Why it stopped: It ran out of memory. Give it more memory in AMP.') } 'True' 25; Press { Button $root 'Start' }; Expect 'and running again' { Name 'Note' } '2 of 3 running' 25
  Press { El 'MusicPause' }; Expect 'pause the music, with the keys' { "$([IO.File]::ReadAllText($log)) $(Name 'MusicState') $(Name 'MusicPause')" } '*music pause True* Paused Go on'
  Press { El 'MusicPause' }; Expect 'go on' { "$(Name 'MusicState') $((El 'MusicSkip').Current.IsEnabled)" } 'Playing True'; Press { El 'MusicSkip' }; Expect 'skip' { "$(Name 'MusicTitle'), $(Name 'MusicNext')" } 'Next song, Nothing queued'
  Press { Button $root 'Stop' }; Answer 'Warn, then wait 5 min'; Expect 'the players are warned' { "$([IO.File]::ReadAllText($log)) $([bool](Find $A::NameProperty 'Stops in 5 min'))" } '*console 1 say The server stops in 5 minutes.* True'
  $stops = [regex]::Matches([IO.File]::ReadAllText($log), '(?m)^stop 1').Count; Press { Button $root 'Stop' }; Answer 'Cancel'; Press { El 'KeyBtn' }; Answer 'Cancel'; Expect 'changing the keys asks first' { "$asked $([bool](Find $A::NameProperty 'Stops in 5 min'))" } '*Change the keys?*the players were told* True'
  Press { Button $root 'Stop' }; Answer 'Call it off'; Expect 'called off, nothing stopped' { "$([IO.File]::ReadAllText($log)) $([bool](Find $A::NameProperty 'Stops in 5 min')) $([regex]::Matches([IO.File]::ReadAllText($log), '(?m)^stop 1').Count - $stops)" } '*console 1 say The stop is called off.* False 0'
  Set-Mode 'readonly'; Press { Button $root 'Restart' }; Answer 'Warn, then wait 5 min'; Expect 'no right to warn: nothing planned' { "$(Name 'Note') $([bool](Find $A::NameProperty 'Restarts in 5 min'))" } 'The players could not be warned, so nothing was done.* False'
  Press { El 'MusicSkip' }; Expect 'music refused: says why' { Name 'MusicNote' } 'AMP does not accept your token*'
  Press { Button $root 'Stop' }; Answer 'Stop now'; Expect 'a key without the right' { Name 'Note' } 'ATM10: Your AMP account is not allowed to do this.'
  Set-Mode 'down'; Press { El 'CheckBtn' }; Expect 'AMP is off: no buttons left' { "$(Name 'State') $(Name 'Note') $([bool](Button $root 'Stop'))" } 'PC is on The server PC is on, but AMP does not answer* False' 25
  Set-Mode 'off'; Press { El 'CheckBtn' }; Expect 'a normal code sees that the PC is off, without a button' { "$(Name 'State') $([bool](El 'WakeBtn'))" } 'PC is off False' 25
  [void]$p.CloseMainWindow(); Expect 'closes' { $p.HasExited } 'True'
  $old = (Get-Item "$box\app.exe").Length; Set-Mode 'false'; Open-App; Expect 'a false file is not installed' { "$(Name 'NewVersion') $((Get-Item "$box\app.exe").Length - $old) $(Test-Path "$box\app.exe.new") $([bool](El 'NewStart'))" } '*could not be installed* 0 False False'; [void]$p.CloseMainWindow(); [void]$p.WaitForExit(5000)
  Set-Mode 'new'; Open-App; Expect 'a new version installs itself' { "$(Name 'NewVersion') $((Get-Item "$box\app.exe").Length - $old)" } 'A new version is installed* 1'
  Set-Mode 'on'; Press { El 'NewStart' }; Expect 'the old one closes' { $p.HasExited } 'True'
  Expect 'the new one opens' { $script:p = Get-Process app -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$box\app.exe" -and $_.MainWindowHandle -ne [IntPtr]::Zero }; [bool]$p } 'True'; $script:root = $A::FromHandle($p.MainWindowHandle); Hide-App
  Expect 'and works' { "$(Name 'Note') $([bool](El 'NewStart'))" } '2 of 3 running False'; [void]$p.CloseMainWindow(); [void]$p.WaitForExit(5000); Open-App; Expect 'the old file is cleaned up' { Test-Path "$box\app.exe.old" } 'False'
  Expect 'the next start needs no key' { Name 'Note' } '2 of 3 running'
  Press { El 'KeyBtn' }; Press { El 'KeyForget' }; Expect 'remove the key' { Test-Path $file } 'False'
  Paste (New-Key @{ u = $url; i = 'id'; s = 'secret'; n = "Al$([char]0x017E)"; k = 'key' }); Expect 'a second-level code: only where there is no address' { Count 'Add address' } '2'
  Set-Mode 'readonly'; Press { Button $root 'Add address' }; Answer 'Add address'; Expect 'refused: says why' { "$(Name 'RouteNote') $([bool](Button $root 'Add address'))" } '*Too many requests are waiting* True'; Set-Mode 'on'
  Press { Button $root 'Add address' }; for ($n = 0; $n -lt 50 -and -not (El 'Sub'); $n++) { Start-Sleep -Milliseconds 100 }
  if ($Shot) { Start-Sleep 1; $r = (Dialog).Current.BoundingRectangle; $b = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [void][T.W]::PrintWindow([IntPtr](Dialog).Current.NativeWindowHandle, $dc, 2); $g.ReleaseHdc($dc); $b.Save(($Shot -replace '\.png$', '-ask.png')) }
  $v = (El 'Sub').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern); Expect 'suggests the name' { $v.Current.Value } 'my-game'
  $v.SetValue('No good'); Expect 'a bad address cannot be sent' { (Button (Dialog) 'Add address').Current.IsEnabled } 'False'
  $v.SetValue('mine'); Answer 'Add address'; Expect 'the request is signed' { [IO.File]::ReadAllText($log) } '*route add 22222222-2222-2222-2222-222222222222 mine True*'
  Expect 'one at a time' { "$(Name 'RouteNote') $([bool](Button $root 'Add address'))" } '*sent. The server PC does this* False'
  Expect 'done, and on the card' { "$(Name 'RouteNote') $([bool](Find $A::NameProperty 'mine.x.test'))" } 'My Game is ready. True' 40
  if ($Shot) { $r = $root.Current.BoundingRectangle; $b = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [void][T.W]::PrintWindow($p.MainWindowHandle, $dc, 2); $g.ReleaseHdc($dc); $b.Save(($Shot -replace '\.png$', '-two.png')) }
  Expect 'only that one can be removed' { Count 'Remove address' } '1'
  Press { Button $root 'Remove address' }; Answer 'Remove address'; Expect 'removed' { "$([IO.File]::ReadAllText($log)) $(Name 'RouteNote') $([bool](Find $A::NameProperty 'mine.x.test'))" } '*route remove My Game  True* is removed. False' 25
  Set-Mode 'readonly'; Press { El 'MakeBtn' }; for ($n = 0; $n -lt 50 -and -not (El 'Find'); $n++) { Start-Sleep -Milliseconds 100 }
  $type = { param($id, $t) (El $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($t) }; & $type 'Find' 'terraria'; & $type 'Title' 'My World'; Answer 'Create server'
  Expect 'no right to create: says why' { "$(Name 'MakeNote') $((El 'MakeBtn').Current.IsEnabled)" } 'My World: Your AMP account is not allowed to do this. True'; Set-Mode 'on'
  Press { El 'MakeBtn' }; for ($n = 0; $n -lt 50 -and -not (El 'Find'); $n++) { Start-Sleep -Milliseconds 100 }; & $type 'Find' 'terraria'; & $type 'Title' 'My World'; Answer 'Create server'
  Expect 'a new server is created' { "$([IO.File]::ReadAllText($log)) $(Name 'MakeNote')" } '*create terraria My World True* My World is created.*'; Expect 'and on its card' { "$([bool](Find $A::NameProperty 'My World')) $([bool](Find $A::NameProperty 'Updating...'))" } 'True True' 25
  Expect 'not while AMP installs it' { Count 'Delete server' } '0'
  Set-Mode 'installed'; Press { Button $root 'Delete server' }; Answer 'Cancel'; Expect 'deleting asks first' { "$asked $([IO.File]::ReadAllText($log) -match 'delete')" } '*Delete My World?*False'
  Expect 'only the own server has the button' { Count 'Delete server' } '1'
  Press { Button $root 'Delete server' }; Answer 'Delete server'; Expect 'deleted' { "$([IO.File]::ReadAllText($log)) $(Name 'MakeNote') $([bool](Find $A::NameProperty 'My World'))" } '*delete 4* My World is deleted.* False' 25
  Set-Mode 'on'; Press { El 'KeyBtn' }; Press { El 'KeyForget' }; $full = New-Key @{ u = $url; i = 'id'; s = 'secret'; n = 'PC'; k = 'key'; o = 'one' }
  Set-Mode 'down'; Paste $full ''; Expect 'a full access key, but AMP is off' { Name 'KeyNote' } 'The server PC is on, but AMP*'
  Set-Mode 'on'; Press { El 'KeySave' }; Expect 'trying again works, though the key is used' { "$(Name 'Note') $([regex]::Matches([IO.File]::ReadAllText($log), '(?m)^key one').Count)" } '* of 3 running 1'; Expect 'and it is second level' { [bool](Button $root 'Add address') } 'True'
  [void]$p.CloseMainWindow(); [void]$p.WaitForExit(5000); Open-App; Expect 'the next start needs no key' { Name 'Note' } '* of 3 running'
  Press { El 'KeyBtn' }; Press { El 'KeyForget' }; Paste $full ''; Expect 'a second time it is refused' { "$(Name 'KeyNote') $(Test-Path $file)" } 'This key was already used* False'
  Set-Mode 'on'; Paste (New-Key @{ u = $url; i = 'id'; s = 'secret'; n = 'PC'; k = 'key' }); Expect 'second level again' { Name 'State' } 'PC is on'
  Set-Mode 'off'; Press { El 'CheckBtn' }; Press { El 'WakeBtn' }; Expect 'the PC is off: a second-level code turns it on' { "$(Name 'State') $(Name 'WakeNote') $([IO.File]::ReadAllText($log))" } 'PC is off The request is on its way.*wake True*' 25
  Set-Mode 'on'; Expect 'it is on again, without pressing anything' { "$(Name 'State') $([bool](El 'WakeBtn')) $([bool](El 'WakeNote'))" } 'PC is on False False' 25
  Press { El 'NewsBtn' }; Answer 'Close'; Expect 'what is new' { $asked } '*Version 10*Turn on PC*Version 1 *'
  Expect 'the keys went nowhere else' { [IO.File]::ReadAllText($log) -match 'LEAK' } 'False'

} catch { $bad++; "FAIL stopped: $_ $($_.InvocationInfo.PositionMessage)" } finally {
  if ($p -and -not $p.HasExited) { $p.Kill() }; if ($fake -and -not $fake.HasExited) { $fake.Kill() }; Start-Sleep 1; Remove-Item $box -Recurse -Force -ErrorAction SilentlyContinue
}
"failures: $bad"; exit [int]($bad -gt 0)
