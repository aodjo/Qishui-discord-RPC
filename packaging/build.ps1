param([switch]$TestBuild)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$buildRoot = Join-Path $workspace '.build'
$dist = Join-Path $workspace 'dist'
$null = New-Item -ItemType Directory -Path $buildRoot,$dist -Force
$compiler = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework C# compiler was not found.' }
$node = (Get-Command node.exe -ErrorAction Stop).Source
$appVersion = (Get-Content -LiteralPath (Join-Path $workspace 'package.json') -Raw -Encoding UTF8 | ConvertFrom-Json).version
if ($appVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid application version.' }
$nodeLicense = Join-Path (Split-Path -Parent $node) 'LICENSE'
if (-not (Test-Path -LiteralPath $nodeLicense)) { throw 'The bundled Node.js license was not found.' }
$version = & $node -p 'process.versions.node'
if ([int]($version.Split('.')[0]) -lt 22) { throw 'Node.js 22 or newer is required to build.' }

$iconPath = Join-Path $buildRoot 'app.ico'
Add-Type -AssemblyName System.Drawing
$pngs = New-Object 'System.Collections.Generic.List[byte[]]'
$sizes = @(16,32,48,256)
foreach ($size in $sizes) {
    $bitmap = New-Object Drawing.Bitmap($size,$size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $scale = $size / 256.0
    $graphics.ScaleTransform($scale,$scale)
    $green = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(30,190,145))
    $white = New-Object Drawing.SolidBrush([Drawing.Color]::White)
    $shape = New-Object Drawing.Drawing2D.GraphicsPath
    $shape.AddArc(8,8,64,64,180,90); $shape.AddArc(184,8,64,64,270,90)
    $shape.AddArc(184,184,64,64,0,90); $shape.AddArc(8,184,64,64,90,90); $shape.CloseFigure()
    $graphics.FillPath($green,$shape)
    $graphics.FillRectangle($white,105,58,18,130)
    $graphics.FillRectangle($white,185,42,18,126)
    $points = [Drawing.PointF[]]@((New-Object Drawing.PointF(105,58)),(New-Object Drawing.PointF(203,38)),(New-Object Drawing.PointF(203,65)),(New-Object Drawing.PointF(105,85)))
    $graphics.FillPolygon($white,$points)
    $graphics.FillEllipse($white,63,165,60,40); $graphics.FillEllipse($white,143,145,60,40)
    $memory = New-Object IO.MemoryStream
    $bitmap.Save($memory,[Drawing.Imaging.ImageFormat]::Png)
    $pngs.Add($memory.ToArray())
    $memory.Dispose(); $graphics.Dispose(); $bitmap.Dispose(); $green.Dispose(); $white.Dispose(); $shape.Dispose()
}
$stream = [IO.File]::Create($iconPath)
$writer = New-Object IO.BinaryWriter($stream)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i=0; $i -lt $sizes.Count; $i++) {
    $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$dimension); $writer.Write([byte]$dimension); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$pngs[$i].Length); $writer.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $writer.Write($png) }
$writer.Dispose()

$stageName = if ($TestBuild) { 'test-payload' } else { 'payload' }
$stage = [IO.Path]::GetFullPath((Join-Path $buildRoot $stageName))
# A rebuild can only remove its own staging directory inside this workspace.
if (-not $stage.StartsWith($buildRoot+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Stage escaped build root.' }
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
$null = New-Item -ItemType Directory -Path $stage,(Join-Path $stage 'runtime'),(Join-Path $stage 'src'),(Join-Path $stage 'scripts') -Force
Copy-Item -LiteralPath $node -Destination (Join-Path $stage 'runtime\node.exe')
Copy-Item -LiteralPath $nodeLicense -Destination (Join-Path $stage 'runtime\LICENSE')
Get-ChildItem -LiteralPath (Join-Path $workspace 'src') -Filter '*.mjs' | Copy-Item -Destination (Join-Path $stage 'src')
foreach ($script in @('read-player.ps1','media-session.ps1','audio-session.cs')) {
    Copy-Item -LiteralPath (Join-Path $workspace "scripts\$script") -Destination (Join-Path $stage 'scripts')
}
foreach ($file in @('config.json','README.md')) { Copy-Item -LiteralPath (Join-Path $workspace $file) -Destination $stage }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'cleanup.ps1') -Destination $stage
Copy-Item -LiteralPath $iconPath -Destination (Join-Path $stage 'app.ico')

$testOutput = Join-Path $buildRoot 'test'
$null = New-Item -ItemType Directory -Path $testOutput -Force
$testInstallRoot = [IO.Path]::GetFullPath((Join-Path $testOutput 'installed-test'))
if (-not $testInstallRoot.StartsWith($buildRoot+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Test install escaped build root.' }
$generated = Join-Path $buildRoot 'BuildPaths.cs'
[IO.File]::WriteAllText($generated,('namespace QishuiPresence { internal static class BuildPaths { public const string TestInstallRoot = @"'+$testInstallRoot.Replace('"','""')+'"; } }'),[Text.Encoding]::UTF8)
$common = @('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001',
    "/win32icon:$iconPath","/win32manifest:$(Join-Path $PSScriptRoot 'app.manifest')",
    '/r:System.dll','/r:System.Core.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
    '/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll')
if ($TestBuild) { $common += '/define:TEST_BUILD' }
$shared = @((Join-Path $PSScriptRoot 'Product.cs'),$generated)

& $compiler @common "/out:$(Join-Path $stage 'QishuiDiscordPresence.exe')" @shared (Join-Path $PSScriptRoot 'Launcher.cs')
if ($LASTEXITCODE -ne 0) { throw 'Launcher compile failed.' }
& $compiler @common "/out:$(Join-Path $stage 'Uninstall.exe')" @shared (Join-Path $PSScriptRoot 'Uninstaller.cs')
if ($LASTEXITCODE -ne 0) { throw 'Uninstaller compile failed.' }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $buildRoot ($stageName+'.zip')
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
$output = if ($TestBuild) { $testOutput } else { $dist }
$setupName = if ($TestBuild) { 'Qishui-Discord-Presence-Setup.exe' } else { "Qishui-Discord-Presence-Setup-$appVersion.exe" }
$setup = Join-Path $output $setupName
& $compiler @common "/out:$setup" "/resource:$zip,payload.zip" @shared (Join-Path $PSScriptRoot 'Installer.cs')
if ($LASTEXITCODE -ne 0) { throw 'Installer compile failed.' }
$uninstallName = if ($TestBuild) { 'Qishui-Discord-Presence-Uninstall.exe' } else { "Qishui-Discord-Presence-Uninstall-$appVersion.exe" }
$uninstall = Join-Path $output $uninstallName
Copy-Item -LiteralPath (Join-Path $stage 'Uninstall.exe') -Destination $uninstall -Force
if (-not $TestBuild) {
    foreach ($pair in @(@($setup,'Qishui-Discord-Presence-Setup.exe'),@($uninstall,'Qishui-Discord-Presence-Uninstall.exe'))) {
        try { Copy-Item -LiteralPath $pair[0] -Destination (Join-Path $output $pair[1]) -Force -ErrorAction Stop }
        catch { Write-Warning ("An older unversioned EXE is in use. Use the new versioned file: " + [IO.Path]::GetFileName($pair[0])) }
    }
}
Get-Item -LiteralPath $setup,$uninstall | Select-Object FullName,Length
Get-FileHash -LiteralPath $setup,$uninstall -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $([IO.Path]::GetFileName($_.Path))" } |
    Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ASCII
