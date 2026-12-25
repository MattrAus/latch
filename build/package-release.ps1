# Local Velopack packaging (no GitHub upload). Requires: .NET 10 SDK, pnpm, vpk 1.2.161
# Default version is read from Directory.Build.props.
# Use -Configuration Debug for a private-repo update test build (reads LATCH_GITHUB_TOKEN
# from %AppData%\Latch\.env.development — never baked into the package).
param(
    [string] $Version = "",
    [ValidateSet("Release", "Debug")]
    [string] $Configuration = "Release",
    [string] $TelemetryUrl = "https://latch-telemetry.mtr.gg/v1/event",
    [string] $OutputDir = "publish",
    [string] $PackId = "Latch",
    [switch] $KeepExistingReleases
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if ([string]::IsNullOrWhiteSpace($Version)) {
    $propsPath = Join-Path $root "Directory.Build.props"
    if (-not (Test-Path $propsPath)) {
        throw "Directory.Build.props is missing; pass -Version or restore the product version file."
    }
    [xml] $props = Get-Content -Path $propsPath -Raw
    $Version = [string] $props.Project.PropertyGroup.Version
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Directory.Build.props is missing <Version>."
    }
    $Version = $Version.Trim()
}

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

Write-Host "Publishing Latch.App $Version ($Configuration)..."
$publishArgs = @(
    'publish', 'src/Latch.App/Latch.App.csproj',
    '-c', $Configuration, '-r', 'win-x64', '--self-contained', 'true',
    '-o', $OutputDir,
    "-p:Version=$Version",
    "-p:InformationalVersion=$Version"
)
if ($TelemetryUrl) {
    $publishArgs += "-p:LatchTelemetryUrl=$TelemetryUrl"
}
if ($env:LATCH_TELEMETRY_INGEST_TOKEN) {
    $publishArgs += "-p:LatchTelemetryIngestToken=$($env:LATCH_TELEMETRY_INGEST_TOKEN)"
}
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

if ($Configuration -eq "Debug") {
    Write-Host "Debug pack: private updates use %AppData%\Latch\.env.development (LATCH_GITHUB_TOKEN)."
}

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
