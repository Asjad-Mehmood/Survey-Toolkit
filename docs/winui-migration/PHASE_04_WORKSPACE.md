# Phase 04 — Native workspace and Fluent design system

**Status:** Native shell compiled in both Windows modes; initial launch probe failed before displaying a window. Instrumented retry located a XamlParseException (0x802B000A) in MainWindow.InitializeComponent before service initialization. Both builds in run 50246338948 succeeded but a minimal Window XAML root still failed at the loader. MainWindow and DiagnosticsPane now construct their controls entirely in C#; run 50246756167 reached the native root but failed when resolving SurveyShellStyle (COMException 0x80004005). Confirmed packaging defect in the prior self-contained ZIP (artifact 17204755210, SHA-256 verified): four runtime PRI files were present but no application PRI. This matches the reported unpackaged publish behavior (see [WindowsAppSDK issue 6720](https://github.com/microsoft/WindowsAppSDK/issues/6720)); the publish target now explicitly copies the generated app resource index and both builds require it. Fixed in [run 50247328894](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50247328894): both deployment modes published the app PRI, and the self-contained runner observed the native titled top-level window through a three-second stability observation (3,855 ms total probe, not a startup-time benchmark). Preview only; no production release or replacement.

## Implemented

- Real native WinUI 3 shell with adaptive NavigationView, search box, back/forward command bar, TabView and status bar. Navigation contains Home, Workspace, Tools, Jobs, Settings, Help and Diagnostics. Six tool routes reuse tabs; Home is permanent; maximum eight open tabs and 32 history entries. Closed tabs are excluded from history.
- Search matches known page/tool names, descriptions and keywords; no execution of file paths/URLs from text. Keyboard shortcuts Ctrl+K, Ctrl+J, Ctrl+W, Alt+Left/Right. Native controls and accessible names, live status and progress where appropriate.
- SurveyX text mark and Fluent theme-resource surfaces, reusable card/hero styles, system accent, spacing/typography, adaptive one/two/three-column tool card layout, responsive brand header. System/light/dark and compact navigation preferences; preview-only schema-1 JSON in distinct LocalAppData path, bounded read and atomic replacement; no account or project data. Native high-contrast system resources are used, but must be tested on Windows.
- Seven primary views and six tool-route views. Home uses DI-backed mock catalog readiness; tool routes explicitly state that live integration is not connected. Synthetic read-only point workspace, no production file import/edit/save; official docs link. No fake production status, no real user account or installer.
- Jobs page demonstrates actual platform-neutral C# distance engine, with a 100,000-segment synthetic workload, expected 500,000 m grid total, progress/cancel and measured individual execution time. Worker runs off UI thread, two worker/eight outstanding limits. Result has no real-world survey accuracy claim and is not a comparative benchmark. Closing the Jobs tab does not cancel work; reopening displays current state. Window exit cancels work.
- Previous file picker, offline WebView2 and tray probes retained under reusable Diagnostics pane, disposed on close. No automatic browser creation or external navigation in embedded content.
- Integrated project references to the six native core libraries and isolated source staging that retains relative paths; publish checks for all assemblies. Existing per-user preview identity remains separate. CI still branch-only; optional process/window launch probe records observed evidence and never claims interactive feature validation.

## Windows interactive test checklist

Run only the unsigned internal build in a disposable/test VM under normal Windows security policy. Extract the whole self-contained ZIP to a new folder and run SurveyX.Toolkit.NativePreview.exe. Do not extract only the executable or install over Flutter.

| Flow | Expected result |
|---|---|
| Home | Six tool cards, status limited to preview, no browser/account/network startup, usable at 720 px and full-screen |
| Navigation | Open Tools, Workspace and Settings; back/forward returns to existing tabs; no duplicate tab; Ctrl+W closes current non-Home tab |
| Search | Ctrl+K then type 'traverse', 'file picker', 'theme'; suggestions navigate to exact allowed screen; unknown input does not launch anything |
| Tabs | Open eight distinct routes including Home, attempt ninth; limit message without closing existing tabs; close one and retry |
| Tools | Entry tabs show unconnected integration status, not misleading installed versions; docs link opens only on click |
| Sample data | Three explicitly synthetic projected points; no file operations; P001-P002 expected 5 m |
| Jobs | Run demo: 100,000 segments and 500,000 m; timing is informational; cancel if running, no partial result; close and reopen Jobs, result retained in session |
| Appearance | Change System/Light/Dark and compact; restart preview; validated values restored from isolated preview preferences; invalid file falls back |
| Diagnostics | Test filename-only picker, offline WebView2 and temporary tray icon; close tab during/after initialization |
| Accessibility | Keyboard focus, tab traversal, screen reader names, dark/light and system high contrast, 100–200% scaling; no content clipping at tested sizes |
| Isolation | Existing Flutter and standalone apps remain unchanged; no production token, updater, registry writes, real project or external web embed |

## Acceptance

- [x] Reusable native controls, theme resources and shell source.
- [x] Source implementation: route/search/tab navigation, mocks, jobs, settings, docs, diagnostics.
- [x] XML and project-reference validation.
- [x] Foundation regression: 74/74 tests and zero warnings/errors in [run 50244943873](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50244943873).
- [x] Both integrated Windows deployment builds passed in [run 50245191733](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50245191733).
- [x] Automated self-contained launch: resource packaging corrected, trace reached App.MainWindow:activated, and a stable titled window was observed in run 50247328894. Evidence artifact 17203503787 (SHA-256 verified).
- [ ] Interactive Windows checks: resize 720–1920 logical px; 100/125/150/200% scaling; screen reader, keyboard only and high contrast; search, opening tabs, close/history and tab overflow.
- [ ] Run/stop demo, verify 500,000 m; navigate during job and reopen Jobs; confirm no production mutations; theme persistence/fallback and file picker/WebView2/tray checks.
- [ ] Verify framework-dependent launch on clean runtime-installed Windows; NSIS separate installer and coexistence. Compare Flutter vs native baseline metrics using Phase 01 protocol. Review actual Windows package locks and commit/enforce integrated graph later.
- [ ] Obtain user feedback on visual design. Full project persistence, embedded tools, real accounts and external integrations remain later phases.

Phase 02 Windows smoke and Phase 03 actual host acceptance remain open until tested. All work isolated on winui-next.
