# Phase 04 — Native workspace and Fluent design system

**Status:** Native shell implementation authored; compiled/runtime verification pending. Preview only; no production release or replacement.

## Implemented

- Real native WinUI 3 shell with adaptive NavigationView, search box, back/forward command bar, TabView and status bar. Navigation contains Home, Workspace, Tools, Jobs, Settings, Help and Diagnostics. Six tool routes reuse tabs; Home is permanent; maximum eight open tabs and 32 history entries. Closed tabs are excluded from history.
- Search matches known page/tool names, descriptions and keywords; no execution of file paths/URLs from text. Keyboard shortcuts Ctrl+K, Ctrl+J, Ctrl+W, Alt+Left/Right. Native controls and accessible names, live status and progress where appropriate.
- SurveyX text mark and Fluent theme-resource surfaces, reusable card/hero styles, system accent, spacing/typography, adaptive one/two/three-column tool card layout, responsive brand header. System/light/dark and compact navigation preferences; preview-only schema-1 JSON in distinct LocalAppData path, bounded read and atomic replacement; no account or project data. Native high-contrast system resources are used, but must be tested on Windows.
- Seven primary views and six tool-route views. Home uses DI-backed mock catalog readiness; tool routes explicitly state that live integration is not connected. Synthetic read-only point workspace, no production file import/edit/save; official docs link. No fake production status, no real user account or installer.
- Jobs page demonstrates actual platform-neutral C# distance engine, with a 100,000-segment synthetic workload, expected 500,000 m grid total, progress/cancel and measured individual execution time. Worker runs off UI thread, two worker/eight outstanding limits. Result has no real-world survey accuracy claim and is not a comparative benchmark. Closing the Jobs tab does not cancel work; reopening displays current state. Window exit cancels work.
- Previous file picker, offline WebView2 and tray probes retained under reusable Diagnostics pane, disposed on close. No automatic browser creation or external navigation in embedded content.
- Integrated project references to the six native core libraries and isolated source staging that retains relative paths; publish checks for all assemblies. Existing per-user preview identity remains separate. CI still branch-only; optional process/window launch probe records observed evidence and never claims interactive feature validation.

## Acceptance

- [x] Reusable native controls, theme resources and shell source.
- [x] Source implementation: route/search/tab navigation, mocks, jobs, settings, docs, diagnostics.
- [x] XML and project-reference validation.
- [ ] CI foundation navigation regression tests and both Windows builds.
- [ ] Actual Windows launch and interactive checks: resize 720–1920 logical px; 100/125/150/200% scaling; screen reader, keyboard only and high contrast; search, opening tabs, close/history and tab overflow.
- [ ] Run/stop demo, verify 500,000 m; navigate during job and reopen Jobs; confirm no production mutations; theme persistence/fallback and file picker/WebView2/tray checks.
- [ ] Verify framework-dependent launch on clean runtime-installed Windows; NSIS separate installer and coexistence. Compare Flutter vs native baseline metrics using Phase 01 protocol. Review actual Windows package locks and commit/enforce integrated graph later.
- [ ] Obtain user feedback on visual design. Full project persistence, embedded tools, real accounts and external integrations remain later phases.

Phase 02 Windows smoke and Phase 03 actual host acceptance remain open until tested. All work isolated on winui-next.
