# Requires Windows, PowerShell 7, .NET 10 SDK and a supported WinUI build toolchain.
# This is an isolated local/CI experiment. It never modifies the legacy toolkit.
[CmdletBinding()]
param(
    [ValidateSet('Both','SelfContained','FrameworkDependent')]
    [string] $Mode = 'Both',
    [switch] $CreateInstaller
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'WinUI XAML compilation must run on Windows.' }
if ($CreateInstaller -and $Mode -eq 'FrameworkDependent') { throw 'Installer requires the self-contained output.' }
$root = Split-Path $PSScriptRoot -Parent
$src = Join-Path $root 'src/SurveyX.Toolkit.NativePreview'
$core = Join-Path (Split-Path $root -Parent) 'native-core'
$runId = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)
$output = Join-Path $root "artifacts/$runId"
New-Item -ItemType Directory -Path $output | Out-Null
$projectName = 'SurveyX.Toolkit.NativePreview.csproj'
[xml] $projectMetadata = Get-Content -LiteralPath (Join-Path $src $projectName) -Raw
$previewVersion = [string] $projectMetadata.Project.PropertyGroup.Version
if ($previewVersion -notmatch '^\d+\.\d+\.\d+-preview$') { throw 'Internal preview version required.' }
$variants = if ($Mode -eq 'Both') { @('self-contained','framework-dependent') }
    elseif ($Mode -eq 'SelfContained') { @('self-contained') } else { @('framework-dependent') }
$results = @()
Push-Location $root
try {
    $sdkVersion = (& dotnet --version)
    if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^10\.0\.') { throw 'Install the .NET 10 SDK.' }
    & dotnet --info
    if ($LASTEXITCODE -ne 0) { throw 'dotnet --info failed.' }
    foreach ($variant in $variants) {
        $stage = Join-Path $output "source-$variant"
        $scratch = Join-Path $stage 'native-winui/src/SurveyX.Toolkit.NativePreview'
        $coreStage = Join-Path $stage 'native-core'
        $publish = Join-Path $output "publish-$variant"
        New-Item -ItemType Directory -Path $scratch,$coreStage | Out-Null
        # Preserve project-reference relative paths in isolated source snapshots.
        Get-ChildItem -LiteralPath $src -File | Copy-Item -Destination $scratch
        # the Survey Toolkit window's code and its images live in subfolders
        foreach ($sub in @('Toolkit','Assets')) {
            $from = Join-Path $src $sub
            if (Test-Path -LiteralPath $from -PathType Container) { Copy-Item -LiteralPath $from -Destination (Join-Path $scratch $sub) -Recurse }
        }
        Copy-Item -LiteralPath (Join-Path $root 'NuGet.Config') -Destination (Join-Path $stage 'native-winui/NuGet.Config')
        Copy-Item -LiteralPath (Join-Path $core 'Directory.Build.props'),(Join-Path $core 'NuGet.Config') -Destination $coreStage
        foreach ($lib in (Get-ChildItem -LiteralPath (Join-Path $core 'src') -Directory)) {
            $target = Join-Path $coreStage "src/$($lib.Name)"
            New-Item -ItemType Directory -Path $target | Out-Null
            Get-ChildItem -LiteralPath $lib.FullName -File | Where-Object {
                $_.Extension -in '.cs','.csproj' -or $_.Name -eq 'packages.lock.json'
            } | Copy-Item -Destination $target
        }
        $project = Join-Path $scratch $projectName
        $selfContained = if ($variant -eq 'self-contained') { 'true' } else { 'false' }
        $publishArgs = @('publish', $project, '-c', 'Release', '-r', 'win-x64',
            '--self-contained', $selfContained, '-p:Platform=x64',
            "-p:WindowsAppSDKSelfContained=$selfContained", '-p:PublishTrimmed=false',
            '-p:PublishSingleFile=false', '-p:PublishAot=false', '--output', $publish)
        & dotnet @publishArgs
        if ($LASTEXITCODE -ne 0) { throw "Publish failed: $variant" }
        $exe = Join-Path $publish 'SurveyX.Toolkit.NativePreview.exe'
        if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Missing executable: $variant" }
        if (-not (Test-Path -LiteralPath (Join-Path $publish 'SurveyX.Toolkit.NativePreview.dll') -PathType Leaf)) { throw "Missing managed assembly: $variant" }
        foreach ($assembly in @('SurveyX.Toolkit.Composition.dll','SurveyX.Toolkit.Presentation.dll','SurveyX.Toolkit.Application.dll','SurveyX.Toolkit.Infrastructure.dll','SurveyX.Toolkit.Contracts.dll','SurveyX.Engine.Core.dll','SurveyX.Toolkit.Tools.dll')) {
            if (-not (Test-Path -LiteralPath (Join-Path $publish $assembly) -PathType Leaf)) { throw "Missing integrated library: $assembly ($variant)" }
        }
        # Include resource index evidence in the build manifest; the project target ensures
        # the exact generated app PRI is copied after publish for unpackaged deployments.
        $resourceFiles = @(Get-ChildItem -LiteralPath $publish -File -Recurse |
            Where-Object { $_.Extension -in '.pri','.xbf' } |
            ForEach-Object { [ordered]@{ path=[IO.Path]::GetRelativePath($publish, $_.FullName); bytes=$_.Length } })
        if (-not ($resourceFiles | Where-Object { $_.path -in @('SurveyX.Toolkit.NativePreview.pri','resources.pri') -and $_.bytes -gt 0 })) {
            throw "Missing application resource index: $variant"
        }
        $lock = Join-Path $scratch 'packages.lock.json'
        if (-not (Test-Path -LiteralPath $lock -PathType Leaf)) { throw "Missing NuGet lock evidence: $variant" }
        Copy-Item -LiteralPath $lock -Destination (Join-Path $output "packages-$variant.lock.json")
        $zip = Join-Path $output "SurveyXToolkitNativePreview-win-x64-$variant.zip"
        [System.IO.Compression.ZipFile]::CreateFromDirectory($publish, $zip,
            [System.IO.Compression.CompressionLevel]::Optimal, $false)
        $results += [ordered]@{ mode=$variant; file=(Split-Path $zip -Leaf);
            bytes=(Get-Item -LiteralPath $zip).Length;
            sha256=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant();
            unpackedBytes=(Get-ChildItem -LiteralPath $publish -Recurse -File | Measure-Object Length -Sum).Sum; resourceFiles=$resourceFiles }
    }
    if ($CreateInstaller) {
        $nsis = Get-Command makensis.exe -ErrorAction SilentlyContinue
        $nsisPath = if ($nsis) { $nsis.Source } else { Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'NSIS/makensis.exe' }
        if (-not (Test-Path -LiteralPath $nsisPath -PathType Leaf)) { throw 'NSIS is required for -CreateInstaller; install it from the official source.' }
        $installer = Join-Path $output 'SurveyXToolkitNativePreview-Setup.exe'
        $payload = Join-Path $output 'publish-self-contained'
        # Generate an exact uninstall manifest from the known payload, never recursive deletion.
        $uninstallList = Join-Path $output 'uninstall-files.nsh'
        $dirs = @(Get-ChildItem -LiteralPath $payload -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending)
        $files = @(Get-ChildItem -LiteralPath $payload -File -Recurse)
        $lines = [System.Collections.Generic.List[string]]::new()
        foreach ($entry in @($dirs) + @($files)) {
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Reparse point in preview payload.' }
            $relative = [IO.Path]::GetRelativePath($payload, $entry.FullName)
            if ($relative -notmatch '^[A-Za-z0-9_. \\-]+$' -or ($relative -split '\\') -contains '..') {
                throw 'Unexpected path in preview payload.'
            }
        }
        foreach ($entry in @($dirs) + @($files)) {
            $relative = [IO.Path]::GetRelativePath($payload, $entry.FullName)
            $lines.Add(('!insertmacro RefuseReparse "$INSTDIR\{0}"' -f $relative))
        }
        foreach ($file in $files) {
            $relative = [IO.Path]::GetRelativePath($payload, $file.FullName)
            $lines.Add(('Delete "$INSTDIR\{0}"' -f $relative))
        }
        foreach ($dir in $dirs) {
            $relative = [IO.Path]::GetRelativePath($payload, $dir.FullName)
            $lines.Add(('RMDir "$INSTDIR\{0}"' -f $relative))
        }
        $lines | Set-Content -LiteralPath $uninstallList -Encoding utf8
        & $nsisPath "/DPUBLISH_DIR=$payload" "/DOUTPUT_FILE=$installer" "/DUNINSTALL_LIST=$uninstallList" (Join-Path $root 'packaging/preview.nsi')
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $installer -PathType Leaf)) { throw 'Preview installer build failed.' }
        $results += [ordered]@{ mode='preview-installer'; file=(Split-Path $installer -Leaf);
            bytes=(Get-Item -LiteralPath $installer).Length;
            sha256=(Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant() }
    }
    $manifest = [ordered]@{
        purpose='UNSIGNED INTERNAL COMPATIBILITY PREVIEW ONLY';
        sdk=$sdkVersion.Trim(); version=$previewVersion; channel='internal-native-preview'; architecture='win-x64'; results=$results
    }
    $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $output 'preview-build.json') -Encoding utf8
    $results | ForEach-Object { '{0}  {1}' -f $_.sha256,$_.file } |
        Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding utf8
    Write-Host "Preview artifacts: $output"
} finally {
    Pop-Location
}
