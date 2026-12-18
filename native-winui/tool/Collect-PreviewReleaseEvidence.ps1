# Collect integrity/dependency evidence only. No signing, shipping, installation, or production feed writes.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$run = Get-ChildItem -LiteralPath (Join-Path $root 'artifacts') -Directory |
    Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if (-not $run) { throw 'Missing build output.' }
$manifest = Get-Content -LiteralPath (Join-Path $run.FullName 'preview-build.json') -Raw | ConvertFrom-Json
$smoke = Get-Content -LiteralPath (Join-Path $run.FullName 'launch-smoke.json') -Raw | ConvertFrom-Json
if ($manifest.channel -ne 'internal-native-preview' -or $smoke.status -ne 'window-observed') { throw 'Preview launch evidence missing.' }
$verified = @()
foreach ($artifact in $manifest.results) {
    if ($artifact.file -notmatch '^SurveyXToolkitNativePreview-win-x64-(self-contained|framework-dependent)\.zip$') { throw 'Unexpected artifact filename.' }
    $path = Join-Path $run.FullName $artifact.file
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw 'Build artifact missing.' }
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -cne $artifact.sha256 -or (Get-Item -LiteralPath $path).Length -ne $artifact.bytes) { throw 'Artifact integrity mismatch.' }
    $verified += [ordered]@{ file = $artifact.file; sha256 = $hash; bytes = $artifact.bytes }
}
if ($verified.Count -ne 2) { throw 'Both preview variants required.' }
$dependencyInventory = @()
foreach ($lock in (Get-ChildItem -LiteralPath $run.FullName -Filter 'packages-*.lock.json' -File)) {
    $json = Get-Content -LiteralPath $lock.FullName -Raw | ConvertFrom-Json -AsHashtable
    foreach ($target in $json.dependencies.Keys) {
        foreach ($package in $json.dependencies[$target].Keys) {
            $entry = $json.dependencies[$target][$package]
            if ($entry.resolved) {
                $dependencyInventory += [ordered]@{ lock = $lock.Name; target = $target; id = $package; version = $entry.resolved; contentHash = $entry.contentHash }
            }
        }
    }
}
if ($dependencyInventory.Count -lt 1) { throw 'Dependency inventory absent.' }
[ordered]@{
    schema = 1
    version = $manifest.version
    channel = 'internal-native-preview'
    sourceCommit = $env:GITHUB_SHA
    launch = $smoke.status
    observedStartupMs = $smoke.elapsedMs
    verifiedArtifacts = $verified
    dependencyInventory = $dependencyInventory
    releaseEligible = $false
    remainingGates = @('Independent numerical acceptance','Interactive Windows/AutoCAD/legacy parity and clean upgrade/rollback',
        'Accessibility and comparable performance measurements','Dependency vulnerability/license review and signed artifacts',
        'Signed updater and beta rollout approval')
} | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $run.FullName 'release-evidence.json') -Encoding utf8
Write-Host 'Internal preview evidence verified. Public release remains locked.'
