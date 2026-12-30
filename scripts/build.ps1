[CmdletBinding()]
param([switch]$UI, [switch]$Publish, [string]$OutputPath = 'artifacts/win-x64')
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    if (Test-Path -LiteralPath '.sdk\dotnet.exe') {
        $env:DOTNET_ROOT = Join-Path $root '.sdk'
        $env:DOTNET_CLI_HOME = $env:DOTNET_ROOT
        $env:NUGET_PACKAGES = Join-Path $root '.sdk\packages'
        $env:APPDATA = Join-Path $root '.sdk\appdata'
        $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
    }
    $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
    function Invoke-DeskIsleBuild {
        & $dotnet @args
        if ($LASTEXITCODE -ne 0) { throw "dotnet exited with $LASTEXITCODE" }
    }
    Invoke-DeskIsleBuild build tests -c Release '-p:UseSharedCompilation=false'
    $testCommand = @('tests/bin/Release/net10.0-windows/DeskIsle.Tests.dll')
    if ($UI) { $testCommand += '--ui' }
    Invoke-DeskIsleBuild @testCommand
    if ($Publish) {
        Invoke-DeskIsleBuild publish src -c Release -r win-x64 --self-contained true -o $OutputPath '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' '-p:DebugType=None' '-p:DebugSymbols=false' '-p:UseSharedCompilation=false'
        $packages = $env:NUGET_PACKAGES
        if (!$packages) { $packages = Join-Path $HOME '.nuget\packages' }
        $assets = Get-Content -Raw -LiteralPath 'src/obj/project.assets.json' | ConvertFrom-Json
        foreach ($id in @('Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64')) {
            $pkg = $assets.libraries.PSObject.Properties | Where-Object { $_.Name -like "$id/*" } | Select-Object -First 1
            if ($pkg) { $path = Join-Path $packages $pkg.Value.path }
            else { $path = (Get-ChildItem -Directory -Path (Join-Path $packages $id) | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName }
            Get-ChildItem -File -LiteralPath $path | Where-Object { $_.Name -like 'LICENSE*' -or $_.Name -like 'THIRD-PARTY*' } | ForEach-Object {
                Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $OutputPath ($id.Split('.')[1] + "-" + $_.Name))
            }
        }
        foreach ($file in @('README.md','ACCEPTANCE.md','scripts/check.ps1')) {
            if (Test-Path -LiteralPath $file) { Copy-Item -LiteralPath $file -Destination $OutputPath }
        }
        Compress-Archive -Path (Join-Path $OutputPath '*') -DestinationPath 'artifacts/DeskIsle-1.0.5-win-x64.zip' -Force
        Get-FileHash 'artifacts/DeskIsle-1.0.5-win-x64.zip'
    }
} finally { Pop-Location }




