# Phase 02 acceptance — disposable Windows VM

Report actual results against [Phase 02](PHASE_02_COMPATIBILITY.md). Every item below starts untested; do not infer success from the source.

## Build and artifact checks

1. Checkout winui-next; record SHA, Windows/Visual Studio SDK/.NET SDK versions.
2. Run the documented Build-Preview.ps1 -Mode Both. Confirm both release publish folders contain a native host, managed assembly and resources; record generated lockfiles, artifact sizes and hashes. Unpack each ZIP and launch the executable without relocating individual files.
3. Framework-dependent test: use a VM snapshot without matching .NET Desktop Runtime / Windows App Runtime, confirm a documented prerequisite or clear error, then install official runtimes and retest. Self-contained variant: clean VM without target runtimes; verify actual launch. WebView2 is a separately tested dependency.
4. Verify both outputs are compatible with non-admin Windows users. Run no untrusted artifacts and do not defeat Windows application policy. Test allocation and launch with network off.

## UI and OS integration

In Phase 04 and later, select **Diagnostics** in the native sidebar to access these original compatibility probes. The workspace now opens on Home.

| Test | Required result |
|---|---|
| App startup | Correct preview title and .NET 10/x64 diagnostics; production Flutter still available |
| Instance handling | Second native preview does not create a competing instance; closing first permits normal launch |
| File dialog | Cancel and select a synthetic CSV, displays only the filename, no read/network request |
| Browser | No browser process/profile startup until activated; sample loads offline in distinct profile; missing runtime produces meaningful fallback; no external navigation |
| Browser close | Close the window during and after lazy initialization; no crash/hanging process |
| Tray | Opt-in icon appears, balloon requested (OS may suppress), remove works, close cleans icon |
| Theme / accessibility | Light/dark/high contrast; keyboard and Narrator, 100%-200% DPI, window scaling/scrolling at 1080p |
| Version coexistence | Flutter/standalone tools, browser data, settings, start menu, registry identities remain unchanged |

## Optional internal installer

Compile using Build-Preview.ps1 -Mode SelfContained -CreateInstaller and trusted NSIS. Test in snapshot with a standard user. Verify distinct installer filename, metadata, installation path and HKCU key, Start menu only. Try /D override and duplicate install; both should refuse. Start preview, try removal and ensure it refuses; exit app and then uninstall. Put a harmless sentinel in the preview Data and an unknown file in preview Program; uninstall must preserve both. Verify Program cleanup for known payloads without deleting unrelated files. Test redirected/junction path in disposable VM; installer must refuse. Test partial failure, denied permissions and removal diagnostics; do not accept as production updater. Do not alter existing Flutter installation while testing.

## Evidence

Record pass/fail/skipped with timestamp, OS, exact executable SHA, screenshot only if synthetic/no account data, and error details. Use Phase 01 benchmark protocol for startup/memory measurements. No sample timings are provided because actual Windows tests have not yet run.
