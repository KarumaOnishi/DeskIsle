[CmdletBinding()]
param()
$ErrorActionPreference = "Stop"
$exe = Join-Path $PSScriptRoot 'DeskIsle.exe'
if (!(Test-Path -LiteralPath $exe)) {
    $exe = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\win-x64\DeskIsle.exe'
}
$test = Start-Process -FilePath $exe -ArgumentList '--check' -WindowStyle Hidden -PassThru -Wait
if ($test.ExitCode -ne 0) { throw "DeskIsle check failed: $($test.ExitCode)" }
Write-Output 'PASS: six WPF windows, isolated desktop and layout persistence. Explorer icon state was not changed.'
