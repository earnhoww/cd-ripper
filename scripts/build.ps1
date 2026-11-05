param([switch]$Package)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
Push-Location $projectRoot
try {
    $localSdk = Join-Path $projectRoot '.tools/dotnet/dotnet.exe'
    $dotnetCommand = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
    $env:DOTNET_CLI_HOME = Join-Path $projectRoot '.tools/cli-home'
    $env:NUGET_PACKAGES = Join-Path $projectRoot '.tools/packages'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    & $dotnetCommand restore CdRip.slnx --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
    & $dotnetCommand build CdRip.slnx --no-restore -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    & $dotnetCommand run --project tests/CdRip.Tests --no-build -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Hardware-independent checks failed.' }
    & $dotnetCommand run --project tests/CdRip.UiTests --no-build -c Release
    if ($LASTEXITCODE -ne 0) { throw 'WPF checks failed.' }
    if ($Package) { & (Join-Path $PSScriptRoot 'package.ps1') -Dotnet $dotnetCommand }
}
finally { Pop-Location }
