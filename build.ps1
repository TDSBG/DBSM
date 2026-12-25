# Builds "Da Bude Smurt Servers.exe", the app to send to a friend. Its colors and styles come from the Management Console next to this folder.
#   powershell -ExecutionPolicy Bypass -File build.ps1        (close the app first)
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Release                      a new version: apps that are out there then say so
param([string]$Out = "$PSScriptRoot\Da Bude Smurt Servers.exe", [switch]$Release)
$ErrorActionPreference = 'Stop'
$console = Join-Path (Split-Path $PSScriptRoot) 'game-servers\src'; $src = "$PSScriptRoot\src"
$tmp = Join-Path $env:TEMP "server-remote-build-$PID"; [void](New-Item -ItemType Directory $tmp)
try {
  $text = [IO.File]::ReadAllText("$console\server-manager.ps1") -replace "`r"
  $styles = [regex]::Match($text, '(?s)<Window\.Resources>.*?</Window\.Resources>').Value; $looks = [regex]::Matches($text, "@\{ (Bg='#[^}]+) \}")
  if (-not $styles -or $looks.Count -ne 2) { throw 'The look was not found in server-manager.ps1.' }
  # The console's own server card, without what only the owner's PC can do: the menu and the Cloudflare note.
  $card = [regex]::Match($text, '(?s)(?<=x:Name="List" AutomationProperties\.Name="Your servers">)<ItemsControl\.ItemTemplate>.*?</ItemsControl\.ItemTemplate>').Value
  foreach ($r in @('<Button Uid="more"[^>]*/>', ''), @('<TextBlock Text="&#xE753;"[^>]*/>', ''), @('<TextBlock Text="\{Binding CfNote\}"[^>]*/>', ''), @('(?=Uid="copy")', 'Visibility="{Binding ShowAddress}" '), @("this PC's memory", "the server PC's memory")) {
    if ([regex]::Matches($card, $r[0]).Count -ne 1) { throw "The server card of the console changed: $($r[0])" }; $card = $card -replace $r
  }
  # What the console knows about each server: its name in AMP, its name here, the join address, the ports, and if it is Minecraft. First the PC's memory in MB.
  . "$console\templates.ps1"; $AppDir = Split-Path $console; . "$console\common.ps1"; $info = Get-Content "$AppDir\website.json" -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ }; $icons = @()
  $lines = @("$([int]((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1MB))") + @(Read-Servers | Group-Object Name | ForEach-Object {
    $g = $_.Group; $n = $_.Name; $sub = $g.Subdomain | Where-Object { $_ } | Select-Object -First 1; $title = $info | Where-Object Name -eq $n | ForEach-Object Title
    if (Test-Path "$AppDir\icons\$n.png") { $icons += "$AppDir\icons\$n.png" }
    @($(if ($title) { $title } else { $n }), $n, (Get-JoinAddress $sub (Get-SrvKind $g[0]) $g[0].Port $Domain), (Format-Ports $g), [bool]($g | Where-Object { Test-Minecraft $_ })) -join "`t"
  })
  [IO.File]::WriteAllLines("$tmp\servers.txt", $lines)
  # Why a server stopped: the console's own list of causes.
  $rules = [regex]::Match([IO.File]::ReadAllText("$console\amp.ps1"), '(?s)\$rules = \[ordered\]@\{(.*?)\n  \}').Groups[1].Value
  $causes = @([regex]::Matches($rules, "(?m)^\s*'([^']+)' = '([^']+)'") | ForEach-Object { "$($_.Groups[1].Value)`t$($_.Groups[2].Value -replace '\bThis PC\b', 'The server PC' -replace '\bthis PC\b', 'the server PC')" }); if ($causes.Count -lt 5) { throw 'The causes were not found in amp.ps1.' }
  [IO.File]::WriteAllLines("$tmp\causes.txt", $causes)
  $version = [int](Get-Content "$PSScriptRoot\version.txt") + [int][bool]$Release; [IO.File]::WriteAllText("$tmp\version.txt", "$version")
  Copy-Item (Join-Path (Split-Path $PSScriptRoot) 'discord-music-bot\branding\avatar.png') "$tmp\Music bot.png"; $icons += "$tmp\Music bot.png"
  $files = @(); $i = 0
  foreach ($look in 'dark', 'light') {   # in the order server-manager.ps1 has them
    $colors = [regex]::Matches($looks[$i++].Groups[1].Value, "(\w+)='(#\w+)'")
    foreach ($w in 'window', 'question') {
      $brushes = -join ($colors | ForEach-Object { '<SolidColorBrush x:Key="c{0}" Color="{1}"/>' -f $_.Groups[1].Value, $_.Groups[2].Value })
      $x = [IO.File]::ReadAllText("$src\$w.xaml").Replace('<!--CARD-->', $card).Replace('<!--STYLES-->', $styles.Replace('</Window.Resources>', "$brushes</Window.Resources>"))
      foreach ($m in $colors) { $x = $x.Replace("`$(`$c.$($m.Groups[1].Value))", $m.Groups[2].Value) }
      if ($x.Contains('$(')) { throw "A color in $w.xaml is unknown." }
      [IO.File]::WriteAllText("$tmp\$w-$look.xaml", $x); $files += "$tmp\$w-$look.xaml"
    }
  }
  # The program goes to other people, so nothing private may be in it. The join addresses in servers.txt are the only thing it knows about the servers.
  $all = ($files + "$src\App.cs" | ForEach-Object { [IO.File]::ReadAllText($_) }) -join "`n"
  if ($all -match '(?i)dabudesmurt\.|\b(?!127\.0\.0\.1|1\.0\.0\.0)\d{1,3}(\.\d{1,3}){3}\b|[a-z0-9._-]+@[a-z0-9-]+\.[a-z]+|\\Users\\|github') { throw "Something private is in the app: $($Matches[0])" }

  Add-Type -AssemblyName System.Drawing
  $img = [Drawing.Image]::FromFile("$console\logo.png"); $bmp = New-Object Drawing.Bitmap 256, 256; $g = [Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = 'HighQualityBicubic'; $g.DrawImage($img, 0, 0, 256, 256); $g.Dispose(); $img.Dispose()
  $png = New-Object IO.MemoryStream; $bmp.Save($png, [Drawing.Imaging.ImageFormat]::Png); $bytes = $png.ToArray(); [IO.File]::WriteAllBytes("$tmp\logo.png", $bytes)
  $w = New-Object IO.BinaryWriter ([IO.File]::Create("$tmp\app.ico")); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]1)   # an .ico with one PNG of 256 px
  $w.Write([uint32]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$bytes.Length); $w.Write([uint32]22); $w.Write($bytes); $w.Close()

  $fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
  & "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ "/out:$Out" "/win32icon:$tmp\app.ico" "/lib:$fx\WPF" `
    /reference:PresentationFramework.dll /reference:PresentationCore.dll /reference:WindowsBase.dll /reference:System.Xaml.dll /reference:System.Security.dll /reference:System.Web.Extensions.dll `
    ($files | ForEach-Object { "/resource:$_,$(Split-Path $_ -Leaf)" }) ($icons | ForEach-Object { "/resource:$_,icon $(Split-Path $_ -Leaf)" }) "/resource:$tmp\servers.txt,servers.txt" "/resource:$tmp\causes.txt,causes.txt" "/resource:$tmp\version.txt,version.txt" "/resource:$tmp\logo.png,logo.png" "$src\App.cs"
  if ($LASTEXITCODE) { throw 'Build failed.' }
  if ($Release) { Send-Worker 'app' @{ version = $version }; [IO.File]::WriteAllText("$PSScriptRoot\version.txt", "$version") }
  "Built $Out, version $version ($([int]((Get-Item $Out).Length / 1KB)) KB)"
} finally { Remove-Item $tmp -Recurse -Force }
