param([Parameter(Mandatory)][string]$Installer)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Run only on a disposable GitHub Actions Windows runner.' }

$Installer = (Resolve-Path $Installer).Path
$program = Join-Path $env:LOCALAPPDATA 'Survey Toolkit\Program'
$settings = 'HKCU:\Software\SurveyToolkit'
$uninstall = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\SurveyToolkit'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ((Test-Path $program) -or (Test-Path $settings) -or (Test-Path $uninstall) -or
    (Get-ItemProperty -Path $run -Name SurveyToolkit -ErrorAction SilentlyContinue)) {
    throw 'The fixture requires a clean Toolkit profile.'
}

$legacy = Join-Path $env:RUNNER_TEMP ('legacy-shared-' + [guid]::NewGuid())
$data = Join-Path $legacy 'data'
New-Item -Path $data -ItemType Directory -Force | Out-Null
$survey = Join-Path $data 'survey.csv'
$dll = Join-Path $legacy 'Unrelated.dll'
Set-Content -Path $survey -Value 'P1,10,20,30'
Set-Content -Path $dll -Value 'unrelated component'
$surveyHash = (Get-FileHash $survey).Hash
$dllHash = (Get-FileHash $dll).Hash

function Check-Legacy {
    if ((Get-FileHash $survey).Hash -ne $surveyHash -or (Get-FileHash $dll).Hash -ne $dllHash) {
        throw 'An unrelated file in the old custom directory changed.'
    }
}

New-Item -Path $settings -Force | Out-Null
Set-ItemProperty -Path $settings -Name InstallDir -Value $legacy
New-Item -Path $uninstall -Force | Out-Null
Set-ItemProperty -Path $uninstall -Name InstallLocation -Value $legacy
Set-ItemProperty -Path $run -Name SurveyToolkit -Value ('"{0}\SurveyToolkit.exe" --tray' -f $legacy)

$p = Start-Process -FilePath $Installer -ArgumentList '/S' -Wait -PassThru
if ($p.ExitCode -ne 0 -or -not (Test-Path (Join-Path $program 'SurveyToolkit.exe')) -or
    (Get-ItemPropertyValue $uninstall InstallLocation) -ne $program -or
    (Get-ItemPropertyValue $run SurveyToolkit) -ne ('"{0}\SurveyToolkit.exe" --tray' -f $program)) {
    throw 'A legacy installation did not move its program and registration to the dedicated folder.'
}
Check-Legacy
$legacyUninstaller = Join-Path $legacy 'Uninstall.exe'
Copy-Item (Join-Path $program 'Uninstall.exe') $legacyUninstaller
$p = Start-Process -FilePath $legacyUninstaller -ArgumentList "/S _?=$legacy" -Wait -PassThru
if ($p.ExitCode -eq 0 -or -not (Test-Path $uninstall) -or -not (Test-Path (Join-Path $program 'SurveyToolkit.exe'))) {
    throw 'A moved copy of the current uninstaller ran outside the dedicated folder.'
}
Check-Legacy

Start-Process -FilePath (Join-Path $program 'Uninstall.exe') -ArgumentList '/S' -Wait
$deadline = (Get-Date).AddSeconds(30)
while (((Test-Path $program) -or (Test-Path $uninstall) -or (Test-Path $settings)) -and (Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 300
}
if ((Test-Path $program) -or (Test-Path $uninstall) -or (Test-Path $settings)) {
    throw 'The current uninstaller did not remove its dedicated program and registration.'
}
Check-Legacy
Remove-Item -LiteralPath $legacy -Recurse -Force
Write-Host 'Legacy survey CSV and unrelated DLL survived the upgrade and uninstall.'
