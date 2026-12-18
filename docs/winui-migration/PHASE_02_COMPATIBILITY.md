# Phase 02 — WinUI 3 compatibility and packaging experiment

**Status:** Both Windows deployment builds passed; installer compilation, locked restore and interactive compatibility checks remain required before this phase is complete. No performance improvement is claimed.  
**Branch:** winui-next  
**Prerequisite:** [Phase 01 baseline](PHASE_01_BASELINE.md); actual Flutter performance and latest release measurements remain open.  
**See:** [Master plan](MASTER_PLAN.md), [native preview README](../../native-winui/README.md), [Windows acceptance checklist](PHASE_02_WINDOWS_SMOKE.md).

## 1. Architecture decision record

| Decision | Choice / justification | Validation needed |
|---|---|---|
| ADR-02-01 | C#/.NET 10 LTS, WinUI 3 XAML; stable Microsoft.WindowsAppSDK 2.7.2; exact Microsoft.Windows.SDK.BuildTools 10.0.28000.3231 NuGet references. Global SDK permits maintained .NET 10 feature-band patches, not preview SDKs. | Real Windows restore, XAML compile, runtime compatibility, inspect generated lockfiles |
| ADR-02-02 | x64 first; technical target min build 17763, API compile target 19041. OS support policy is separate from technical min. Keep Windows 10 compatibility as a test question, not a security support claim. | Clean Windows 11 and supported Windows 10 OS editions; ARM64 deferred |
| ADR-02-03 | Unpackaged WinUI (WindowsPackageType None) to fit the existing direct-distribution model. Compare .NET and Windows App SDK self-contained vs both framework-dependent. Default preview is self-contained; no single-file/trimming/AOT assumptions. | Compare artifact size, launch, memory and prerequisites on clean VM. Windows App SDK/runtime servicing and WebView2 still require policy |
| ADR-02-04 | Native test shell, no feature claims, no account/web API in spike. Lazy WebView2 control with offline content and separately scoped profile. | Check actual runtime, local HTML, navigation controls, input/high DPI, missing runtime handling |
| ADR-02-05 | Standard user, distinct native preview executable, mutex, product and storage. Separate NSIS setup artifact; no self-update or existing production registration; portable ZIP alternative. | Compile and test install/duplicate, busy app, uninstall and coexistence |
| ADR-02-06 | Maintain general purpose engine libraries without WinUI/OS dependency in Phase 03. Do not add CAD or numeric dependencies until package, license and performance review with real reference data. | Verify selected PROJ binding & native DLLs, NetTopologySuite, Math.NET, Win2D, file formats and license before integrating |
| ADR-02-07 | Keep production Flutter release available; single isolated branch-specific Windows build workflow, no publish/release credentials, artifacts limited retention. | Check run evidence and user-owned Windows acceptance; do not merge to main just to test |

Pinned package versions are referenced in the app project; generated transitive locks require first successful restore. Do not claim reproducible binaries solely because direct dependency versions are pinned.

### Installation and identity separation

| Item | Native preview only |
|---|---|
| EXE | SurveyX.Toolkit.NativePreview.exe |
| Root | %LOCALAPPDATA%\SurveyX Digital\Toolkit Native Preview |
| Program | ...\Program |
| WebView2 profile | ...\Data\WebView2 |
| Local mutex | Local\SurveyX.Toolkit.NativePreview |
| HKCU uninstall key | ...\Uninstall\SurveyXToolkitNativePreview |
| Start menu | SurveyX Toolkit Native Preview |
| Artifacts | SurveyXToolkitNativePreview-win-x64-*.zip, SurveyXToolkitNativePreview-Setup.exe |

There is NO production latest.json, SurveyToolkit-Setup.exe, v1/v0 release tag, existing account import, automatic installation, startup registration or server event. Preview installer rejects an overridden path, existing preview program, and active preview. Its mutex prevents preview launches while installing/removing. The optional uninstaller permits only the expected fixed path and known payload list; it is nonrecursive and preserves unknown files, data and legacy installations. Reparse paths are refused. This preventive design is not evidence of successful Windows install/uninstall.

## 2. Implemented spike components

- Native XAML application and App lifetime, isolated instance/mutex, environment diagnostics, native file picker (file name only; no reading or uploading files).
- WebView2 lazy probe, local HTML with restricted CSP and script disabled, navigation limited to about:blank, new windows, downloads, permissions and web/native messages rejected.
- Native notification-area opt-in probe through Shell_NotifyIcon, separate identity, best-effort notification on standard user, icon cleanup on normal exit. No background service or startup registration.
- Per-monitor DPI manifest and standard-user execution; theme-aware WinUI resources. Final responsive shell and professional visual design belong to Phase 04.
- PowerShell build routine, separate source copies, two publish profiles, ZIP, optional preview NSIS script, per-variant sizes/hash/lock evidence. No auto-update or production tool installer.
- Branch-filtered CI configuration for compile and artifact evidence only; no release publisher. Workflow execution and output must be checked before reporting success.

## 3. Dependencies and validation references

- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)
- [Windows App SDK stable releases](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/release-channels)
- [Microsoft.WindowsAppSDK](https://www.nuget.org/packages/Microsoft.WindowsAppSDK)
- [Microsoft.Windows.SDK.BuildTools](https://www.nuget.org/packages/Microsoft.Windows.SDK.BuildTools/)
- [Unpackaged WinUI](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/unpackage-winui-app)
- [Self-contained setup](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps)
- [WebView2 in WinUI](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/webview2)
- [WebView2 security](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security)

## 4. Observed CI result (18 December 2026)

- Initial job failed with CS1739 due to using the .NET WebView2 environment method instead of the WinRT projection. The corrected WinUI call uses CreateWithOptionsAsync with the isolated user data path.
- [Successful build run 50232280647](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50232280647), head e31b702f565570001648ed85e30dedc21d13470e, completed restore, compile, publish for both x64 modes, and artifact upload.
- [Build evidence artifact](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50232280647/artifacts/17198292116) (4,849-byte archive) includes build metadata, package locks and checksum file; archive checksum verified, both deployment locks identical; package graph/hash formats reviewed. Lock placement/enforcement in the Windows build is pending.
- [Self-contained preview artifact](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50232280647/artifacts/17197403115) (96,090,270-byte outer Actions archive; SHA-256 7c61c72eab41dbc03e78e1dafda5b82666a8709651070c84cd9f9e9489804d53). Download requires GitHub repository access; retention is seven days. This is not a stable release, signed installer or verified runtime launch.

### Build artifact measurements (from the verified build evidence)

CI SDK 10.0.405, x64. These are actual publish sizes from the evidence manifest, not runtime working set or startup timings. The framework-dependent archive was built but was not uploaded separately.

| Mode | ZIP bytes | Unpacked bytes |
|---|---:|---:|
| Self-contained | 96,648,670 | 241,377,047 |
| Framework-dependent | 28,642,415 | 82,417,525 |

Both lockfiles match byte-for-byte; resolved packages include Windows App SDK 2.7.2, Windows SDK BuildTools 10.0.28000.3231, and WebView2 1.0.3719.77. This review does not establish third-party vulnerability/license clearance or interactive runtime compatibility.

## 5. Gate

- [x] Select stable C#/.NET/WinUI target, record packaging strategy and OS assumptions.
- [x] Create isolated native XAML project and source-level probes.
- [x] Add local/CI build routines and separate preview packaging.
- [x] Run local XML/JSON/static structure checks and confirm production files unmodified.
- [x] Restore, compile and publish both outputs on a Windows build agent; verify artifact metadata and upload logs. Inspect downloaded binary contents during smoke testing.
- [x] Review real Windows lockfiles, compare both modes and verify build-evidence archive SHA-256.
- [ ] Commit Windows project lockfile, enforce and verify locked restore in next WinUI build.
- [ ] Compile optional NSIS installer and run interactive clean-VM smoke matrix.
- [ ] Compare real size/startup/working set between modes and baseline Flutter on equal hardware; record framework choice.
- [ ] Check dependencies/OS policy on actual machines, record limitations and approve Phase 03 integration.

This stage does not certify production readiness, a lower memory footprint or a faster application. The Linux authoring environment cannot execute WinUI or PowerShell/NSIS here. A build success alone is not an interactive smoke test.
