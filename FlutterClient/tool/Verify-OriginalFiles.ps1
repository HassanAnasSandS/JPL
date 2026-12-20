param([string]$Baseline = 'original-files.sha256.json')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$repositoryRoot = Split-Path -Parent $projectRoot
$entries = Get-Content -LiteralPath (Join-Path $PSScriptRoot $Baseline) -Raw | ConvertFrom-Json
$changed = @()
foreach ($entry in $entries) {
    $target = Join-Path $repositoryRoot $entry.path
    if (-not (Test-Path -LiteralPath $target -PathType Leaf)) {
        $changed += "Missing: $($entry.path)"
    } elseif ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $entry.sha256) {
        $changed += "Changed: $($entry.path)"
    }
}
if ($changed.Count -gt 0) {
    $changed | Write-Output
    throw "$($changed.Count) pre-existing files differ from the starting snapshot."
}
Write-Output "Verified $($entries.Count) pre-existing files: all hashes unchanged."
