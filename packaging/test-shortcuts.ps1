$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$output = [IO.Path]::GetFullPath((Join-Path $workspace '.build\shortcut-tests'))
if (-not $output.StartsWith($workspace+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Test directory escaped workspace.' }
$null = New-Item -ItemType Directory -Path $output -Force
$compiler = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path $output 'ShortcutTests.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 /r:System.Core.dll "/out:$exe" (Join-Path $PSScriptRoot 'Product.cs') (Join-Path $PSScriptRoot 'ShortcutTests.cs')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $exe $output
exit $LASTEXITCODE
