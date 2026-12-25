# Builds the app, opens it against a made-up panel and presses its buttons. Touches nothing real.
#   powershell -ExecutionPolicy Bypass -File tests\remote-test.ps1 [-Shot picture.png]        needs Python; exit code 0 = all passed
param([string]$Shot)
$ErrorActionPreference = 'Stop'; Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
$app = Split-Path $PSScriptRoot; $box = Join-Path $env:TEMP "remote-test-$PID"; [void](New-Item -ItemType Directory $box); $log = "$box\log.txt"; [IO.File]::WriteAllText($log, '')
$script:bad = 0; $A = [Windows.Automation.AutomationElement]; $p = $fake = $null
function Find($prop, $value) { $root.FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition $prop, $value)) }
function El($id) { Find $A::AutomationIdProperty $id }
function Name($id) { $e = El $id; if ($e) { $e.Current.Name } }
function Press($e) { $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Button($in, $text) { $in.FindFirst('Descendants', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $text), (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Button)))) }
function Dialog { Find $A::ControlTypeProperty ([Windows.Automation.ControlType]::Window) }
function Answer($text) {
  for ($n = 0; $n -lt 50 -and -not (Dialog); $n++) { Start-Sleep -Milliseconds 100 }
  $d = Dialog; $script:asked = @($d.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' '; Press (Button $d $text)
}
function Expect($what, [scriptblock]$get, $want, $seconds = 8) {
  $end = (Get-Date).AddSeconds($seconds); do { $got = try { "$(& $get)" } catch { "$_" }; if ($got -like $want) { break }; Start-Sleep -Milliseconds 100 } while ((Get-Date) -lt $end)
  $ok = $got -like $want; if (-not $ok) { $script:bad++ }; "$(if ($ok) { 'pass' } else { "FAIL (got '$got')" }) $what"
}
function Open-App { $script:p = Start-Process "$box\app.exe" -PassThru; for ($n = 0; $n -lt 100 -and $p.MainWindowHandle -eq [IntPtr]::Zero; $n++) { Start-Sleep -Milliseconds 100; $p.Refresh() }; $script:root = $A::FromHandle($p.MainWindowHandle) }
function Set-Mode($m) { [void](Invoke-RestMethod "$url/mode/$m") }
function Paste($code, $token = 'amp') { foreach ($b in @('CodeBox', $code), @('TokenBox', $token)) { (El $b[0]).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($b[1]) }; Press (El 'KeySave') }
function New-Key($h) { 'DBS1.' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($h | ConvertTo-Json -Compress))) }
$l = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0; $l.Start(); $port = $l.LocalEndpoint.Port; $l.Stop(); $url = "http://127.0.0.1:$port"
try {
  & "$app\build.ps1" -Out "$box\app.exe"
  $fake = Start-Process python "`"$PSScriptRoot\fake-panel.py`" $port `"$log`"" -WindowStyle Hidden -PassThru; for ($n = 0; $n -lt 50; $n++) { try { Set-Mode 'on'; break } catch { Start-Sleep -Milliseconds 100 } }
  $env:LOCALAPPDATA = "$box\local"; $file = "$box\local\DaBudeSmurtServers\key.dat"; $good = New-Key @{ u = $url; i = 'id'; s = 'secret' }
  Open-App; Expect 'first start asks for a key' { [bool](El 'CodeBox') } 'True'
  Paste 'hello'; Expect 'something else is refused' { Name 'KeyNote' } '*starts with DBS1.'; Paste 'DBS1.abc'; Expect 'half a code is refused' { Name 'KeyNote' } '*not complete*'; Paste $good ' '; Expect 'the token is asked for' { Name 'KeyNote' } 'Paste your AMP token too*'
  Paste (New-Key @{ u = 'http://example.com'; i = 'id'; s = 'secret' }); Expect 'an address without encryption is refused' { Name 'KeyNote' } '*not safe*'
  Paste (New-Key @{ u = $url; i = 'id'; s = 'wrong' }); Expect 'Cloudflare refuses' { Name 'KeyNote' } 'The access code does not work*'
  Paste $good 'wrong'; Expect 'AMP refuses' { "$(Name 'KeyNote') $((El 'KeySave').Current.IsEnabled)" } 'AMP does not accept your token* True'
  Expect 'nothing was saved, keys went nowhere else' { "$(Test-Path $file) $([IO.File]::ReadAllText($log) -match 'LEAK')" } 'False False'
  Paste $good; Expect 'connected' { Name 'Note' } '1 of 3 running'
  Expect 'the numbers' { @('ATM10', "My Game $([char]0x0416)", '1 of 10', '8.7 GB', '2%', '2 spikes', 'longest 14.3 s', 'Online: Alex', 'TCP 25567', 'Suspended' | Where-Object { Find $A::NameProperty $_ }).Count } '10'
  Expect 'one Start button: none for a suspended server' { $root.FindAll('Descendants', (New-Object Windows.Automation.AndCondition (New-Object Windows.Automation.PropertyCondition $A::NameProperty, 'Start'), (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Button)))).Count } '1'
  Expect 'the music card' { "$(Name 'MusicTitle'), $(Name 'MusicState'), $(Name 'MusicNext'), $([bool](El 'NewVersion'))" } 'Bad Boys, Playing, 3 songs queued, False'
  Expect 'the key is saved encrypted' { $t = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($file)); "$($t.Length -gt 100) $($t -match 'DBS1|amp')" } 'True False'
  if ($Shot) {
    Add-Type -Namespace T -Name W -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);'
    $r = $root.Current.BoundingRectangle; $b = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [void][T.W]::PrintWindow($p.MainWindowHandle, $dc, 2); $g.ReleaseHdc($dc); $b.Save($Shot)
  }
  Press (Button $root 'Stop'); Answer 'Cancel'; Expect 'stop asks, and names the players' { $asked } '*Stop ATM10?*Playing now: Alex. They will be disconnected.*'; Expect 'cancel sends nothing' { [IO.File]::ReadAllText($log) } ''
  Press (Button $root 'Restart'); Answer 'Restart now'; Expect 'restart' { [IO.File]::ReadAllText($log) } 'restart 1*'; Expect 'says so' { [bool](Find $A::NameProperty 'Restarting...') } 'True'
  Press (Button $root 'Start'); Expect 'start needs no question' { [IO.File]::ReadAllText($log) } '*start 2*'; Expect 'both run' { Name 'Note' } '2 of 3 running' 25
  Press (Button $root 'Stop'); Answer 'Stop now'; Expect 'why it stopped' { [bool](Find $A::NameProperty 'Why it stopped: It ran out of memory. Give it more memory in AMP.') } 'True' 25; Press (Button $root 'Start'); Expect 'and running again' { Name 'Note' } '2 of 3 running' 25
  Press (El 'MusicPause'); Expect 'pause the music, with the keys' { "$([IO.File]::ReadAllText($log)) $(Name 'MusicState') $(Name 'MusicPause')" } '*music pause True* Paused Go on'
  Press (El 'MusicPause'); Expect 'go on' { "$(Name 'MusicState') $((El 'MusicSkip').Current.IsEnabled)" } 'Playing True'; Press (El 'MusicSkip'); Expect 'skip' { "$(Name 'MusicTitle'), $(Name 'MusicNext')" } 'Next song, Nothing queued'
  Press (Button $root 'Stop'); Answer 'Warn, then wait 5 min'; Expect 'the players are warned' { "$([IO.File]::ReadAllText($log)) $([bool](Find $A::NameProperty 'Stops in 5 min'))" } '*console 1 say The server stops in 5 minutes.* True'
  $stops = [regex]::Matches([IO.File]::ReadAllText($log), '(?m)^stop 1').Count; Press (Button $root 'Stop'); Answer 'Call it off'; Expect 'called off, nothing stopped' { "$([IO.File]::ReadAllText($log)) $([bool](Find $A::NameProperty 'Stops in 5 min')) $([regex]::Matches([IO.File]::ReadAllText($log), '(?m)^stop 1').Count - $stops)" } '*console 1 say The stop is called off.* False 0'
  Set-Mode 'readonly'; Press (Button $root 'Restart'); Answer 'Warn, then wait 5 min'; Expect 'no right to warn: nothing planned' { "$(Name 'Note') $([bool](Find $A::NameProperty 'Restarts in 5 min'))" } 'The players could not be warned, so nothing was done.* False'
  Press (El 'MusicSkip'); Expect 'music refused: says why' { Name 'MusicNote' } 'AMP does not accept your token*'
  Press (Button $root 'Stop'); Answer 'Stop now'; Expect 'a key without the right' { Name 'Note' } 'ATM10: Your AMP account is not allowed to do this.'
  Set-Mode 'down'; Press (El 'CheckBtn'); Expect 'the PC is off: no buttons left' { "$(Name 'Note') $([bool](Button $root 'Stop'))" } 'The PC with the servers does not answer* False' 25
  [void]$p.CloseMainWindow(); Expect 'closes' { $p.HasExited } 'True'
  Set-Mode 'new'; Open-App; Expect 'a newer version is announced' { [bool](El 'NewVersion') } 'True'; Expect 'the next start needs no key' { Name 'Note' } '2 of 3 running'
  Press (El 'KeyBtn'); Press (El 'KeyForget'); Expect 'remove the key' { Test-Path $file } 'False'

} catch { $bad++; "FAIL stopped: $_ $($_.InvocationInfo.PositionMessage)" } finally {
  if ($p -and -not $p.HasExited) { $p.Kill() }; if ($fake -and -not $fake.HasExited) { $fake.Kill() }; Start-Sleep 1; Remove-Item $box -Recurse -Force -ErrorAction SilentlyContinue
}
"failures: $bad"; exit [int]($bad -gt 0)
