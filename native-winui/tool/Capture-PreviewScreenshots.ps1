# Capture the actual compiled native preview on the CI Windows desktop.
# Only the existing isolated launch-probe mode is used; no sign-in, network requests or user files.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Windows required.' }
$root = Split-Path $PSScriptRoot -Parent
$run = Get-ChildItem -LiteralPath (Join-Path $root 'artifacts') -Directory |
    Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if (-not $run) { throw 'Missing build output.' }
$folder = Join-Path $run.FullName 'publish-self-contained'
$exe = Join-Path $folder 'SurveyX.Toolkit.NativePreview.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Missing compiled preview.' }
$output = Join-Path $run.FullName 'screenshots'
New-Item -ItemType Directory -Path $output -Force | Out-Null
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class CaptureWin {
  [StructLayout(LayoutKind.Sequential)]
  public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, uint attr, out RECT rect, int size);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
}
'@
[void][CaptureWin]::SetThreadDpiAwarenessContext([IntPtr](-4))
$routes = [ordered]@{
    'home' = 'Survey-Toolkit-Home'
    'home-dark' = 'Survey-Toolkit-Home-Dark'
    'updates' = 'Survey-Toolkit-Updates'
    'tools/roadpro' = 'Survey-Toolkit-RoadPro'
    'tools/auto-draft' = 'Survey-Toolkit-AutoDrafting'
    'tools/excel-to-kml' = 'Survey-Toolkit-ExcelToKML'
    'settings' = 'Survey-Toolkit-Settings'
    'help' = 'Survey-Toolkit-Help'
    'tools/folder-manager' = 'Survey-Toolkit-FolderManager'
    'account' = 'Survey-Toolkit-SignIn'
    'community' = 'Survey-Toolkit-Community'
    'details/excel-to-kml' = 'Survey-Toolkit-Details'
    'palette' = 'Survey-Toolkit-Palette'
}
$env:SURVEYX_PREVIEW_LAUNCH_PROBE = '1'
try {
    foreach ($route in $routes.Keys) {
        $env:SURVEYX_PREVIEW_CAPTURE_ROUTE = $route
        $name = $routes[$route] + '.png'
        $p = Start-Process -FilePath $exe -WorkingDirectory $folder -PassThru
        try {
            $deadline = [DateTime]::UtcNow.AddSeconds(35)
            do {
                Start-Sleep -Milliseconds 300
                $p.Refresh()
                if ($p.HasExited) { throw "Preview exited with $($p.ExitCode)." }
            } while ($p.MainWindowHandle -eq 0 -and [DateTime]::UtcNow -lt $deadline)
            $hwnd = $p.MainWindowHandle
            if ($hwnd -eq 0) { throw "No preview window found for $route." }
            [void][CaptureWin]::ShowWindow($hwnd,3)
            [void][CaptureWin]::SetWindowPos($hwnd,[IntPtr](-1),0,0,0,0,0x43)
            [void][CaptureWin]::SetForegroundWindow($hwnd)
            Start-Sleep -Seconds 3
            $p.Refresh()
            if ($p.HasExited) {
                $trace = Join-Path $env:LOCALAPPDATA 'SurveyX Digital\Toolkit Native Preview\Data\ci-launch-trace.txt'
                if (Test-Path -LiteralPath $trace) { Get-Content -LiteralPath $trace -Tail 8 | ForEach-Object { Write-Host "trace: $_" } }
                throw "Preview exited during capture of $route."
            }
            $rect = [CaptureWin+RECT]::new()
            if ([CaptureWin]::DwmGetWindowAttribute($hwnd,9,[ref]$rect,16) -ne 0) {
                if (-not [CaptureWin]::GetWindowRect($hwnd,[ref]$rect)) { throw 'Window bounds unavailable.' }
            }
            $screenW = [CaptureWin]::GetSystemMetrics(0); $screenH = [CaptureWin]::GetSystemMetrics(1)
            $x = [Math]::Max(0,$rect.Left); $y = [Math]::Max(0,$rect.Top)
            $w = [Math]::Min($screenW,$rect.Right)-$x; $h = [Math]::Min($screenH,$rect.Bottom)-$y
            if ($w -lt 300 -or $h -lt 200) { throw 'Window crop is invalid.' }
            $bitmap = [System.Drawing.Bitmap]::new($w,$h)
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                try { $graphics.CopyFromScreen($x,$y,0,0,[System.Drawing.Size]::new($w,$h)) }
                catch {
                    $dc = $graphics.GetHdc()
                    try { if (-not [CaptureWin]::PrintWindow($hwnd,$dc,2)) { throw 'Window capture failed.' } }
                    finally { $graphics.ReleaseHdc($dc) }
                }
                $bitmap.Save((Join-Path $output $name),[System.Drawing.Imaging.ImageFormat]::Png)
                Write-Host "Captured $route at ${w}x${h}: $name"
            } finally { $graphics.Dispose(); $bitmap.Dispose() }
        } finally {
            if ($p -and -not $p.HasExited) {
                [void]$p.CloseMainWindow()
                if (-not $p.WaitForExit(5000)) { $p.Kill(); $p.WaitForExit() }
            }
        }
    }
    # a page that could not be drawn is noted in the probe's trace: show those lines
    $trace = Join-Path $env:LOCALAPPDATA 'SurveyX Digital\Toolkit Native Preview\Data\ci-launch-trace.txt'
    if (Test-Path -LiteralPath $trace) { Select-String -LiteralPath $trace -Pattern 'Render ' | ForEach-Object { Write-Host "trace: $($_.Line)" } }
} finally {
    Remove-Item Env:SURVEYX_PREVIEW_LAUNCH_PROBE -ErrorAction SilentlyContinue
    Remove-Item Env:SURVEYX_PREVIEW_CAPTURE_ROUTE -ErrorAction SilentlyContinue
}
