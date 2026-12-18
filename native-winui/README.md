# SurveyX Toolkit native workspace preview

Consolidated engineering preview (Phases 11–22, after the Phase 10 shell) of the [migration plan](../docs/winui-migration/MASTER_PLAN.md). This is a real WinUI 3/C# source project and isolated native workspace, **not the production Toolkit or a feature-complete release**.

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

The app includes adaptive navigation/tabs, global search, native calculation jobs, an explicit account pane, isolated SQLite storage and recovery, read-only Windows tool inventory, public companion release checks and verified-byte package staging. No downloaded installer or plugin is executed. First-run update mode remains manual; users may enable daily release checks and update notices while the preview is running. Startup registration is opt-in and limited to the isolated per-user installation. A second launch signals the existing workspace instead of creating a second instance. The preview remains unsigned, uses a separate preview channel and does not automatically update itself. The three production web tools are available as explicit, lazy private WebView2 workspaces, with native back/forward/reload/stop, guarded export saving, browser fallback and a one-time account handoff for verified testers. Web account handoff, upload/export, tab retention and full interactive acceptance on representative Windows machines remain release checks. Auto Drafting and Project Folder Manager have explicit reviewed local companion launch panels; RoadPro has bounded CAD/bundle diagnostics, command reference and safe inert plugin staging. Account-code handoff is held until an approved signer pin is configured. Signed installer/update/rollback and actual AutoCAD plugin acceptance remain gated. The optional diagnostics probe is still offline.

The new **Engineering** workspace adds local versioned project snapshots, restricted WGS84/UTM conversion, CSV/XLSX import, paged points with edit/undo and plan view, deterministic engineering methods and staged interoperable exports. These are preview workflows, not a certified replacement for CAD or survey production workflows.

- [Consolidated implementation and release gates](../docs/winui-migration/PHASES_11_22_ENGINEERING_PREVIEW.md)
- [Phase 10 companion and RoadPro integration](../docs/winui-migration/PHASE_10_COMPANION_ROADPRO.md)
- [Phase 9 embedded web workspaces](../docs/winui-migration/PHASE_09_WEB_WORKSPACES.md)
- [Phase 8 Windows integration](../docs/winui-migration/PHASE_08_WINDOWS_INTEGRATION.md)
- [Phase 7 package manager](../docs/winui-migration/PHASE_07_PACKAGE_MANAGER.md)
- [Phase 4 native workspace](../docs/winui-migration/PHASE_04_WORKSPACE.md)
- [Compatibility decisions and acceptance checklist](../docs/winui-migration/PHASE_02_COMPATIBILITY.md)
- [Manual Windows acceptance instructions](../docs/winui-migration/PHASE_02_WINDOWS_SMOKE.md)

No release-tag workflow, production feed or Flutter installer is changed.
