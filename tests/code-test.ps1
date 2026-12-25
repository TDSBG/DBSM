# Tests parts of the app without showing a window: updating next to another open copy, and two servers with the same name.
#   powershell -ExecutionPolicy Bypass -File tests\code-test.ps1        exit code 0 = all passed
param([string]$Exe)   # a built app, otherwise it builds one
$ErrorActionPreference = 'Stop'; $box = Join-Path $env:TEMP "code-test-$PID"; [void](New-Item -ItemType Directory $box); $bad = 0
function Expect($what, $got, $want) { $ok = "$got" -ceq "$want"; if (-not $ok) { $script:bad++ }; "$(if ($ok) { 'pass' } else { "FAIL (got '$got')" }) $what" }
try {
  if (-not $Exe) { $Exe = "$box\DBSM.exe"; [void](& "$(Split-Path $PSScriptRoot)\build.ps1" -Out $Exe -From 'http://127.0.0.1:9/{0}') }
  Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
  $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Exe)); $app = $asm.GetType('Program'); $any = [Reflection.BindingFlags]'Static, Instance, Public, NonPublic'
  $me = "$box\app.exe"; 'the new version' | Set-Content $me; 'the last version' | Set-Content "$me.old"; $app.GetField('Exe', $any).SetValue($null, $me); $held = [IO.File]::Open("$me.old", 'Open', 'Read', 'None')   # as while another copy runs
  $sum = (Get-FileHash $me -Algorithm SHA256).Hash.ToLower()
  Expect 'another copy already updated the file: fine' $(try { [void]$app.GetMethod('Install', $any).Invoke($null, @(5, $sum)); 'ok' } catch { "$_" }) 'ok'
  Expect 'otherwise it is downloaded' $(try { [void]$app.GetMethod('Install', $any).Invoke($null, @(5, ('0' * 64))); 'ok' } catch { 'tried' }) 'tried'; $held.Close()

  $p = [Activator]::CreateInstance($app, $true); $server = $asm.GetType('Server'); $list = $app.GetField('servers', $any).GetValue($p); $ids = "$([guid]::NewGuid())", "$([guid]::NewGuid())"
  foreach ($id in $ids) { $s = [Activator]::CreateInstance($server, $true); $server.GetField('Id', $any).SetValue($s, $id); $server.GetField('Name', $any).SetValue($s, 'Same name'); [void]$list.GetType().GetMethod('Add').Invoke($list, @(, $s)) }
  # A made-up panel, only to see which server is asked for.
  $web = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0; $web.Start(); $panel = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($asm.GetType('Panel'))
  foreach ($f in $asm.GetType('Panel').GetFields($any) | Where-Object { $_.FieldType -eq [string] -and -not $_.IsLiteral }) { $f.SetValue($panel, 'x') }; $asm.GetType('Panel').GetField('url', $any).SetValue($panel, "http://127.0.0.1:$($web.LocalEndpoint.Port)"); $app.GetField('panel', $any).SetValue($p, $panel)
  [void]$app.GetMethod('Power', $any).Invoke($p, @('gone', 'start')); Start-Sleep -Milliseconds 300; Expect 'a server that is gone: nothing is asked' $web.Pending() 'False'
  [void]$app.GetMethod('Power', $any).Invoke($p, @($ids[1], 'start')); for ($i = 0; $i -lt 50 -and -not $web.Pending(); $i++) { Start-Sleep -Milliseconds 100 }
  $line = if ($web.Pending()) { $c = $web.AcceptTcpClient(); (New-Object IO.StreamReader $c.GetStream()).ReadLine(); $c.Close() }; Expect 'two servers with one name: the pressed one starts' $line "POST /api/shards/$($ids[1])/start HTTP/1.1"
} finally { if ($held) { $held.Close() }; if ($web) { $web.Stop() }; Remove-Item $box -Recurse -Force -ErrorAction SilentlyContinue }
"failures: $bad"; [Environment]::Exit([int]($bad -gt 0))
