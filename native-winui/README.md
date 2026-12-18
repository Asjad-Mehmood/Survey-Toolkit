# SurveyX Toolkit native workspace preview

Phase 04 of the [migration plan](../docs/winui-migration/MASTER_PLAN.md). This is a real WinUI 3/C# source project and isolated native workspace, **not the production Toolkit or a feature-complete release**.

## Build prerequisites

- Windows x64, preferably a disposable Windows 11 test VM. WinUI compatibility with older supported OS editions must be verified separately.
- Microsoft .NET 10 SDK (both global.json and project enforce .NET 10) and a supported WinUI toolchain/Windows SDK.
- Official Microsoft Edge WebView2 Runtime for the optional browser probe. A framework-dependent build additionally needs the matching .NET Desktop Runtime and Windows App Runtime.
- PowerShell 7. Optional NSIS for the per-user installer.

From this directory:

```powershell
pwsh -File ./tool/Build-Preview.ps1 -Mode Both
pwsh -File ./tool/Build-Preview.ps1 -Mode SelfContained -CreateInstaller
```

The isolated fresh output lives in artifacts/`<run>`. Both publishing strategies are built from separate source snapshots preserving the six native core library project references. ZIPs contain the complete publish directory, not a single extracted EXE. The build outputs SDK version, per-variant package lockfiles, sizes, SHA-256 checksums and an evidence manifest. Direct package versions are exact. The integrated Windows graph is regenerated and captured for lock review; native-core CI independently enforces its committed locks.

Extract the appropriate ZIP to a new arbitrary **test-only** folder and start SurveyX.Toolkit.NativePreview.exe as a standard user. For the optional installer, use only a disposable test account and the separate preview path. It is unsigned and intended for development, not public distribution. Do not disable Windows security or change organizational policy to run it.

The app includes adaptive navigation/tabs, global search, a synthetic workspace, tool catalog, a background calculation demo, appearance settings and diagnostics. It loads no live embedded web content, accesses no legacy preferences, never requests an account, and manages no survey tool installations. Help links open the official docs only on user action. Theme and compact-navigation settings persist only under the distinct preview root. Its file picker only displays a name; the optional lazy WebView2 probe renders static offline HTML using a separate profile; its tray probe requests a balloon and removes its opt-in icon on normal exit. These behaviors require interactive Windows testing. A CI-only launch probe can observe a process and window; it does not certify UI usability, DPI or performance.

- [Phase 4 native workspace](../docs/winui-migration/PHASE_04_WORKSPACE.md)
- [Compatibility decisions and acceptance checklist](../docs/winui-migration/PHASE_02_COMPATIBILITY.md)
- [Manual Windows acceptance instructions](../docs/winui-migration/PHASE_02_WINDOWS_SMOKE.md)

No release-tag workflow, production feed or Flutter installer is changed.
