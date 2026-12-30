$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $target = Join-Path $root 'artifacts'
    [void][IO.Directory]::CreateDirectory($target)
    $destination = Join-Path $target 'DeskIsle-1.0.5-source.zip'
    $file = [IO.File]::Open($destination,[IO.FileMode]::Create)
    $archive = [IO.Compression.ZipArchive]::new($file,[IO.Compression.ZipArchiveMode]::Create)
    try {
        $files = @(Get-ChildItem -File -Path 'src','tests','scripts')
        $files += @(Get-Item -LiteralPath 'README.md','DEVELOPMENT.md','ACCEPTANCE.md','DeskIsle-Codex.md','Directory.Build.props','DeskIsle.slnx','.gitignore','.editorconfig' -Force)
        foreach ($entry in $files) {
            $name = $entry.FullName.Substring($root.Length+1).Replace('\','/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$entry.FullName,$name)
        }
    } finally { $archive.Dispose(); $file.Dispose() }
    Get-FileHash -LiteralPath $destination
} finally { Pop-Location }



