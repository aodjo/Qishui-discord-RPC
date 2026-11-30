$ErrorActionPreference = 'Stop'
$projectDir = Split-Path -Parent $PSScriptRoot
$nodeCommand = Get-Command node.exe -ErrorAction SilentlyContinue
if (-not $nodeCommand) { throw 'Node.js 22 or newer is required: https://nodejs.org/' }
$sodaProcesses = @(Get-CimInstance Win32_Process -Filter "name = 'SodaMusic.exe'")
$sodaMain = $sodaProcesses | Where-Object { $_.CommandLine -notmatch '--type=' } | Select-Object -First 1
if ($sodaMain -and $sodaMain.CommandLine -notmatch '--force-renderer-accessibility') {
    Write-Host 'Qishui must restart once to expose its song information. Close Qishui from its tray menu, then run start.cmd again.'
    exit 1
}
if (-not $sodaMain) {
    $installRoot = Join-Path $env:LOCALAPPDATA 'Programs\Soda Music'
    $sodaExe = Get-ChildItem -LiteralPath $installRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+(\.\d+)+$' } |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName 'SodaMusic.exe' } |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $sodaExe) { throw 'Qishui Music installation was not found.' }
    # This is the interactive music app that the user is starting.
    Start-Process -FilePath $sodaExe -ArgumentList '--force-renderer-accessibility','--disable-background-timer-throttling','--disable-renderer-backgrounding'
}
& $nodeCommand.Source (Join-Path $projectDir 'src\index.mjs')
exit $LASTEXITCODE
