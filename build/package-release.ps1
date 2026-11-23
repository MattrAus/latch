# Local Velopack packaging (no GitHub upload). Requires: .NET 9 SDK, pnpm, vpk 1.2.161
# Default version matches Latch.App.csproj (0.x pre-release until 1.0).
param(
    [string] $Version = "0.1.1",
    [string] $GitHubRepoUrl = "https://github.com/MattrAus/latch",
    [string] $TelemetryUrl = "https://latch-telemetry.mtr.gg/v1/event",
    [string] $OutputDir = "publish",
    [string] $PackId = "Latch",
    [switch] $KeepExistingReleases
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $KeepExistingReleases -and (Test-Path "Releases")) {
    Remove-Item -Recurse -Force "Releases"
}

Write-Host "Building Latch.UI..."
Push-Location src/Latch.UI
pnpm install
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "pnpm install failed with exit code $LASTEXITCODE" }
pnpm build
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "pnpm build failed with exit code $LASTEXITCODE" }
Pop-Location

Write-Host "Publishing Latch.App $Version..."
$publishArgs = @(
    'publish', 'src/Latch.App/Latch.App.csproj',
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-o', $OutputDir,
    "-p:Version=$Version",
    "-p:InformationalVersion=$Version",
    "-p:LatchGitHubRepoUrl=$GitHubRepoUrl"
)
if ($TelemetryUrl) {
    $publishArgs += "-p:LatchTelemetryUrl=$TelemetryUrl"
}
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Write-Host "Packing with Velopack..."
.\build\get-release-notes.ps1 -Version $Version -OutputPath ".tmp-release-notes.md" | Out-Null
$packArgs = @(
    'pack',
    '-u', $PackId,
    '-v', $Version,
    '-p', $OutputDir,
    '-r', 'win-x64',
    '-e', 'Latch.exe',
    '--packTitle', 'Latch',
    '--packAuthors', 'MattrAus',
    '--noPortable',
    '-i', 'src/Latch.App/Assets/Latch.ico'
)
if (Test-Path ".tmp-release-notes.md") {
    $packArgs += @('--releaseNotes', '.tmp-release-notes.md')
}
& vpk @packArgs
$packExit = $LASTEXITCODE
Remove-Item ".tmp-release-notes.md" -Force -ErrorAction SilentlyContinue
if ($packExit -ne 0) { throw "vpk pack failed with exit code $packExit" }
Remove-Item "Releases/RELEASES" -Force -ErrorAction SilentlyContinue

Write-Host "Done. Setup EXE is under Releases/"