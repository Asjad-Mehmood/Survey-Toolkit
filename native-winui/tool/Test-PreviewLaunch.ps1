# CI-only noninteractive launch probe. Never installs, signs in, changes preferences or accesses user files.
[CmdletBinding()]
param([int] $TimeoutSeconds = 25)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Windows is required.' }
$root = Split-Path $PSScriptRoot -Parent
$run = Get-ChildItem -LiteralPath (Join-Path $root 'artifacts') -Directory |
    Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if (-not $run) { throw 'Missing build output.' }
$folder = Join-Path $run.FullName 'publish-self-contained'
$exe = Join-Path $folder 'SurveyX.Toolkit.NativePreview.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Missing self-contained executable.' }
$evidence = [ordered]@{
    purpose = 'Automated process and top-level window probe, not interactive UI or performance certification'
    status = 'not-run'
    windowTitle = $null
    elapsedMs = $null
    reason = $null
}
$traceFile = Join-Path $env:LOCALAPPDATA 'SurveyX Digital/Toolkit Native Preview/Data/ci-launch-trace.txt'
$env:SURVEYX_PREVIEW_LAUNCH_PROBE = '1'
$p = $null
$watch = [Diagnostics.Stopwatch]::StartNew()
try {
    $p = Start-Process -FilePath $exe -WorkingDirectory $folder -PassThru
    while ($watch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $p.Refresh()
        if ($p.HasExited) {
            $evidence.status = 'failed'
            $evidence.reason = "Process exited before window appeared (exit $($p.ExitCode))."
            break
        }
        if ($p.MainWindowHandle -ne [IntPtr]::Zero -and $p.MainWindowTitle -like 'SurveyX Toolkit*') {
            # Observe a stable window, not a briefly created handle before a startup crash.
            Start-Sleep -Seconds 3
            $p.Refresh()
            if ($p.HasExited) {
                $evidence.status = 'failed'
                $evidence.reason = "Process exited during window stability observation (exit $($p.ExitCode))."
                break
            }
            if ($p.MainWindowHandle -ne [IntPtr]::Zero -and $p.MainWindowTitle -like 'SurveyX Toolkit*') {
                $evidence.status = 'window-observed'
                $evidence.windowTitle = $p.MainWindowTitle
                break
            }
        }
        Start-Sleep -Milliseconds 250
    }
    if ($evidence.status -eq 'not-run') {
        $evidence.status = 'unverified'
        $evidence.reason = 'No visible top-level preview window in the runner desktop session within the observation bound.'
    }
} catch {
    $evidence.status = 'failed'
    $evidence.reason = "Launch probe failed ($($_.Exception.GetType().Name))."
} finally {
    $evidence.elapsedMs = [math]::Round($watch.Elapsed.TotalMilliseconds)
    if ($p -and -not $p.HasExited) {
        # Only terminate the exact child process started by this probe.
        [void]$p.CloseMainWindow()
        if (-not $p.WaitForExit(5000)) { $p.Kill(); $p.WaitForExit() }
    }
    Remove-Item Env:SURVEYX_PREVIEW_LAUNCH_PROBE -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $traceFile -PathType Leaf) {
        Get-Content -LiteralPath $traceFile | ForEach-Object { Write-Host $_ }
        Copy-Item -LiteralPath $traceFile -Destination (Join-Path $run.FullName 'ci-launch-trace.txt')
    }
    $evidence | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $run.FullName 'launch-smoke.json') -Encoding utf8
}
Write-Host ($evidence | ConvertTo-Json -Compress)
if ($evidence.status -ne 'window-observed') { throw $evidence.reason }
