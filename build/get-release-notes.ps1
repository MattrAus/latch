param(
    [Parameter(Mandatory = $true)]
    [string] $Version,
    [string] $ChangelogPath = "CHANGELOG.md",
    [string] $OutputPath = ""
)

$ErrorActionPreference = "Stop"
$cleanVersion = ($Version.Trim() -replace '^v', '')

if (-not (Test-Path $ChangelogPath)) {
    exit 0
}

$lines = Get-Content -Path $ChangelogPath -Encoding UTF8
$escaped = [Regex]::Escape($cleanVersion)
$headerPattern = "^##\s+\[?v?$escaped\]?(\s+-.*|\s*)$"

$capturing = $false
$captured = New-Object System.Collections.Generic.List[string]

foreach ($line in $lines) {
    if (-not $capturing) {
        if ($line -match $headerPattern) {
            $capturing = $true
        }
        continue
    }

    if ($line -match '^##\s+\[?') {
        break
    }

    $captured.Add($line)
}

$body = ($captured -join "`n").Trim()
if ($OutputPath -and $body) {
    [System.IO.File]::WriteAllText($OutputPath, $body + "`n", (New-Object System.Text.UTF8Encoding($false)))
}

Write-Output $body
