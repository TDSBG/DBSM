# Builds "DBSM.exe", the app to send to a friend. Its colors and styles come from the Management Console next to this folder.
#   powershell -ExecutionPolicy Bypass -File build.ps1        (close the app first)
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Release                      publishes the version in version.txt on GitHub: apps that are out there then update themselves.
#   First raise version.txt, write what is new in CHANGELOG.md, commit and push.
param([string]$Out = "$PSScriptRoot\DBSM.exe", [switch]$Release, [string]$From = "https://github.com/TDSBG/DBSM/releases/download/v{0}/DBSM.exe")
$ErrorActionPreference = 'Stop'
$version = [int](Get-Content "$PSScriptRoot\version.txt")
if ($Release) {
  $notes = [regex]::Match(([IO.File]::ReadAllText("$PSScriptRoot\CHANGELOG.md") -replace "`r"), "(?ms)^## Version $version\n(.+?)(?=^## |\z)").Groups[1].Value.Trim()
  if (-not $notes) { throw "Write what is new under '## Version $version' in CHANGELOG.md first." }
  $head = git -C $PSScriptRoot rev-parse HEAD
  if ((git -C $PSScriptRoot status --porcelain -uno) -or "$(git -C $PSScriptRoot ls-remote origin refs/heads/main)" -notlike "$head*") { throw 'Commit and push everything first, so that the release matches the code on GitHub.' }
  $tag = "$(git -C $PSScriptRoot ls-remote origin "refs/tags/v$version")"
  if ($tag -and $tag -notlike "$head*") { throw "Version $version is already published. Raise version.txt." }
}
$console = Join-Path (Split-Path $PSScriptRoot) 'game-servers\src'; $src = "$PSScriptRoot\src"
$tmp = Join-Path $env:TEMP "server-remote-build-$PID"; [void](New-Item -ItemType Directory $tmp)
try {
  $text = [IO.File]::ReadAllText("$console\server-manager.ps1") -replace "`r"
  $styles = [regex]::Match($text, '(?s)<Window\.Resources>.*?</Window\.Resources>').Value; $looks = [regex]::Matches($text, "@\{ (Bg='#[^}]+) \}")
  if (-not $styles -or $looks.Count -ne 2) { throw 'The look was not found in server-manager.ps1.' }
  # The console's own server card, without what only the owner's PC can do: the menu and the Cloudflare note. In the menu's place: the buttons of second-level codes.
  $route = '<Button Uid="route" Style="{StaticResource Small}" Tag="{Binding Id}" Content="{Binding RouteText}" ToolTip="{Binding RouteTip}" Visibility="{Binding ShowRoute}" AutomationProperties.HelpText="{Binding Name}"/>' +
    '<Button Uid="delete" Style="{StaticResource Icon}" Tag="{Binding Id}" Content="&#xE74D;" ToolTip="Delete this server. Asks first" Visibility="{Binding ShowDelete}" AutomationProperties.Name="Delete server" AutomationProperties.HelpText="{Binding Name}"/>'
  $card = [regex]::Match($text, '(?s)(?<=x:Name="List" AutomationProperties\.Name="Your servers">)<ItemsControl\.ItemTemplate>.*?</ItemsControl\.ItemTemplate>').Value
  foreach ($r in @('<Button Uid="more"[^>]*/>', $route), @('<TextBlock Text="&#xE753;"[^>]*/>', ''), @('<TextBlock Text="\{Binding CfNote\}"[^>]*/>', ''), @("this PC's memory", "the server PC's memory")) {
    if ([regex]::Matches($card, $r[0]).Count -ne 1) { throw "The server card of the console changed: $($r[0])" }; $card = $card -replace $r
  }
  # The rows of the console's game picker.
  $row = [regex]::Match($text, '(?s)(?<=x:Name="GameList".*?)<ListBox\.ItemContainerStyle>.*?</ListBox\.ItemContainerStyle>').Value.Replace('{Binding Title}', '{Binding [0]}'); if (-not $row) { throw 'The game picker of the console changed.' }
  # What the console knows about each server: its name in AMP, its name here, and if it is Minecraft. First the PC's memory in MB.
  # Not the join addresses: everybody can download the app. It asks for them online, with the friend's keys.
  . "$console\templates.ps1"; $AppDir = Split-Path $console; . "$console\common.ps1"; $info = Get-Content "$AppDir\website.json" -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ }; $icons = @()
  $lines = @("$([int]((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1MB))") + @(Read-Servers | Group-Object Name | ForEach-Object {
    $g = $_.Group; $n = $_.Name; $title = $info | Where-Object Name -eq $n | ForEach-Object Title
    if (Test-Path "$AppDir\icons\$n.png") { $icons += "$AppDir\icons\$n.png" }
    @($(if ($title) { $title } else { $n }), $n, [bool]($g | Where-Object { Test-Minecraft $_ })) -join "`t"
  })
  [IO.File]::WriteAllLines("$tmp\servers.txt", $lines)
  # The games a second-level code can make a server of: the list of the console. AMP's own is 20 MB, too much to send to a friend.
  $games = @(Get-AmpGames | ForEach-Object { "$($_.Title)`t$($_.Slug)" }); if (-not $games) { throw 'The games of AMP were not found on this PC.' }
  [IO.File]::WriteAllLines("$tmp\games.txt", $games)
  # Why a server stopped: the console's own list of causes.
  $rules = [regex]::Match([IO.File]::ReadAllText("$console\amp.ps1"), '(?s)\$rules = \[ordered\]@\{(.*?)\n  \}').Groups[1].Value
  $causes = @([regex]::Matches($rules, "(?m)^\s*'([^']+)' = '([^']+)'") | ForEach-Object { "$($_.Groups[1].Value)`t$($_.Groups[2].Value -replace '\bThis PC\b', 'The server PC' -replace '\bthis PC\b', 'the server PC')" }); if ($causes.Count -lt 5) { throw 'The causes were not found in amp.ps1.' }
  [IO.File]::WriteAllLines("$tmp\causes.txt", $causes)
  [IO.File]::WriteAllText("$tmp\version.txt", "$version`n$From")
  Copy-Item (Join-Path (Split-Path $PSScriptRoot) 'discord-music-bot\branding\avatar.png') "$tmp\Music bot.png"; $icons += "$tmp\Music bot.png"
  $files = @(); $i = 0
  foreach ($look in 'dark', 'light') {   # in the order server-manager.ps1 has them
    $colors = [regex]::Matches($looks[$i++].Groups[1].Value, "(\w+)='(#\w+)'")
    foreach ($w in 'window', 'question', 'new', 'news') {
      $brushes = -join ($colors | ForEach-Object { '<SolidColorBrush x:Key="c{0}" Color="{1}"/>' -f $_.Groups[1].Value, $_.Groups[2].Value })
      $x = [IO.File]::ReadAllText("$src\$w.xaml").Replace('<!--CARD-->', $card).Replace('<!--GAMEROW-->', $row).Replace('<!--STYLES-->', $styles.Replace('</Window.Resources>', "$brushes</Window.Resources>"))
      foreach ($m in $colors) { $x = $x.Replace("`$(`$c.$($m.Groups[1].Value))", $m.Groups[2].Value) }
      if ($x.Contains('$(')) { throw "A color in $w.xaml is unknown." }
      [IO.File]::WriteAllText("$tmp\$w-$look.xaml", $x); $files += "$tmp\$w-$look.xaml"
    }
  }
  # The program goes to other people, so nothing private may be in it. 
  $all = ($files + "$src\App.cs" + "$tmp\servers.txt" + "$tmp\games.txt" + "$PSScriptRoot\CHANGELOG.md" | ForEach-Object { [IO.File]::ReadAllText($_) }) -join "`n"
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
    ($files | ForEach-Object { "/resource:$_,$(Split-Path $_ -Leaf)" }) ($icons | ForEach-Object { "/resource:$_,icon $(Split-Path $_ -Leaf)" }) "/resource:$tmp\servers.txt,servers.txt" "/resource:$tmp\games.txt,games.txt" "/resource:$PSScriptRoot\CHANGELOG.md,CHANGELOG.md" "/resource:$tmp\causes.txt,causes.txt" "/resource:$tmp\version.txt,version.txt" "/resource:$tmp\logo.png,logo.png" "$src\App.cs"
  if ($LASTEXITCODE) { throw 'Build failed.' }
  if ($Release) {   # the file first: apps look for it as soon as the version is announced. Safe to run again if it stopped halfway
    $asset = "$tmp\$(Split-Path $From -Leaf)"; Copy-Item $Out $asset; [IO.File]::WriteAllText("$tmp\notes.md", $notes)
    if ($tag) { gh release upload "v$version" $asset --clobber --repo TDSBG/DBSM } else { gh release create "v$version" $asset --repo TDSBG/DBSM --target $head --title "Version $version" --notes-file "$tmp\notes.md" }
    if ($LASTEXITCODE) { throw 'Publishing on GitHub failed. Nothing was announced.' }
    Send-Worker 'app' @{ version = $version; sha256 = (Get-FileHash $asset -Algorithm SHA256).Hash.ToLower() }
  }
  "Built $Out, version $version ($([int]((Get-Item $Out).Length / 1KB)) KB)"
} finally { Remove-Item $tmp -Recurse -Force }
