param([string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
Push-Location $projectRoot
try {
    # Each run gets a new output directory. Existing builds and user files are never removed.
    $buildName = 'CdRip-win-x64-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6)
    $output = Join-Path $projectRoot ('.artifacts/' + $buildName)
    New-Item -ItemType Directory -Path $output | Out-Null
    & $Dotnet publish src/CdRip.Desktop -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -p:PublishSingleFile=false -p:RestoreLockedMode=true -o $output
    if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed.' }
    & $Dotnet publish src/CdRip.Diagnostics -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -p:RestoreLockedMode=true -o (Join-Path $output 'diagnostics')
    if ($LASTEXITCODE -ne 0) { throw 'Diagnostic publish failed.' }
    Copy-Item -LiteralPath (Join-Path $projectRoot 'licenses') -Destination $output -Recurse
    foreach ($file in @('README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md')) {
        Copy-Item -LiteralPath (Join-Path $projectRoot $file) -Destination $output
    }
    Copy-Item -LiteralPath (Join-Path $projectRoot 'docs') -Destination $output -Recurse
    $sourceDir = Join-Path $output 'source'
    New-Item -ItemType Directory -Path $sourceDir | Out-Null
    foreach ($dependency in (Get-Content (Join-Path $PSScriptRoot 'dependency-sources.json') -Raw | ConvertFrom-Json)) {
        $cached = Join-Path $projectRoot ('.tools/' + $dependency.file)
        if (!(Test-Path -LiteralPath $cached)) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $cached) | Out-Null
            Invoke-WebRequest -Uri $dependency.url -OutFile $cached -UseBasicParsing
        }
        if ((Get-FileHash -LiteralPath $cached -Algorithm SHA256).Hash -ne $dependency.sha256) { throw ('Source checksum mismatch: ' + $dependency.file) }
        Copy-Item -LiteralPath $cached -Destination $sourceDir
    }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $sourceArchive = Join-Path $sourceDir 'CdRip-source.zip'
    $archive = [IO.Compression.ZipFile]::Open($sourceArchive, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $sourceFiles = @()
        foreach ($folder in @('src', 'tests', 'vendor', 'scripts', 'docs', 'licenses', '.github')) {
            $sourceFiles += Get-ChildItem -LiteralPath (Join-Path $projectRoot $folder) -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
        }
        foreach ($file in @('CdRip.slnx', 'Directory.Build.props', 'global.json', 'NuGet.Config', '.gitignore', 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'CD_RIPPER_PLAN.md', 'AGENTS.md')) {
            $sourceFiles += Get-Item -LiteralPath (Join-Path $projectRoot $file)
        }
        foreach ($file in $sourceFiles) {
            $entryName = $file.FullName.Substring($projectRoot.Length + 1).Replace([char]92, [char]47)
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally { $archive.Dispose() }
    $manifest = Get-ChildItem -LiteralPath $output -Recurse -File | Sort-Object FullName | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash + '  ' + $_.FullName.Substring($output.Length + 1).Replace([char]92, [char]47)
    }
    $manifest | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding UTF8
    $zipPath = $output + '.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($output, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $true)
    Write-Host ('Portable folder: ' + $output)
    Write-Host ('Portable archive: ' + $zipPath)
}
finally { Pop-Location }
