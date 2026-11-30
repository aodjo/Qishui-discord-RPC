param([Parameter(Mandatory=$true)][string]$InstallRoot, [int]$WaitPid, [string]$ProductId)
$ErrorActionPreference = 'Stop'
if ($ProductId -notin @('QishuiDiscordPresence','QishuiDiscordPresence.BuildTest')) { throw 'Unexpected product identity' }
$root = [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\')
$scriptRoot = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
if (-not [String]::Equals($root,$scriptRoot,[StringComparison]::OrdinalIgnoreCase)) { throw 'Cleanup root mismatch' }
if ($ProductId -eq 'QishuiDiscordPresence') {
    $expected = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\QishuiDiscordPresence'
    if (-not [String]::Equals($root,$expected,[StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected installation directory' }
} elseif ((Split-Path -Leaf $root) -ne 'installed-test' -or (Split-Path -Leaf (Split-Path -Parent $root)) -ne 'test') {
    throw 'Unexpected build test directory'
}
$manifest = Join-Path $root 'install.manifest'
$lines = [IO.File]::ReadAllLines($manifest)
if ($lines.Length -lt 2 -or $lines[0] -ne "QISHUI-PRESENCE-1|$ProductId" -or
    -not [String]::Equals([IO.Path]::GetFullPath($lines[1]).TrimEnd('\'),$root,[StringComparison]::OrdinalIgnoreCase)) { throw 'Manifest mismatch' }
try { Wait-Process -Id $WaitPid -Timeout 15 -ErrorAction Stop } catch { if (Get-Process -Id $WaitPid -ErrorAction SilentlyContinue) { throw } }
# All final targets are fixed children of the verified product installation root.
foreach ($name in @('Uninstall.exe','cleanup.ps1','install.manifest')) {
    $target = Join-Path $root $name
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Force }
}
$directories = New-Object 'System.Collections.Generic.HashSet[string]'
foreach ($relative in ($lines | Select-Object -Skip 2)) {
    $full = [IO.Path]::GetFullPath((Join-Path $root $relative))
    if (-not $full.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Outside installation root' }
    $parent = [IO.Path]::GetDirectoryName($full)
    while ($parent -and -not [String]::Equals($parent,$root,[StringComparison]::OrdinalIgnoreCase)) {
        [void]$directories.Add($parent)
        $parent = [IO.Path]::GetDirectoryName($parent)
    }
}
foreach ($directory in ($directories | Sort-Object Length -Descending)) {
    if ([IO.Directory]::Exists($directory) -and [IO.Directory]::GetFileSystemEntries($directory).Length -eq 0) { [IO.Directory]::Delete($directory,$false) }
}
if ([IO.Directory]::Exists($root) -and [IO.Directory]::GetFileSystemEntries($root).Length -eq 0) { [IO.Directory]::Delete($root,$false) }
