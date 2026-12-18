# SurveyX Toolkit — Native Windows Migration and Engineering Platform Plan

**Status:** Proposed architecture and phased implementation roadmap • 18 December 2026  
**Scope:** Survey Toolkit Windows desktop application, its existing integrations, and future native surveying engines.  
**Source repository:** https://github.com/Asjad-Mehmood/Survey-Toolkit  
**Target release:** Next major release; final version number to be selected from the current release history. No production changes have been made.

## Executive decision

Migrate the Toolkit shell from Flutter/Dart to C#/.NET and WinUI 3. Preserve every existing production workflow before replacing its Flutter dependencies. Build independently testable engineering libraries and a local-first project model so the desktop platform can grow into a serious surveying and civil-engineering workspace. Do not rewrite a tool merely because it is embedded in the old application. Maintain the stable Flutter release until the native replacement passes feature, security, accuracy, performance, and rollout gates.

The migration is an opportunity to change architecture, not a guarantee that WinUI is intrinsically faster. Browser-embedded tools still use browser resources. Prove the improvements using comparable release-build measurements and optimize bottlenecks individually.

## 1. Verified starting point

The following facts are from the current default branch of Survey-Toolkit, not assumed from the website's marketing:

- The desktop app is built with Flutter 3.47.7 / Dart (the Dart constraint in pubspec.yaml is ^3.13.5). Its Windows host uses C++17 and CMake.
- The current installer is NSIS; it is per-user and places SurveyToolkit.exe in the user's local application-data directory. Existing standalone tool installations have their own uninstallers.
- The workspace embeds three web applications via WebView2: Excel to KML (/app), Traverse & Level (/traverse/app), and Slope Calculator (/slope-calculation/app).
- Auto Drafting and Project Folder Manager are Flutter package dependencies pinned to specific Git commits; they are embedded as widgets, not WebView pages. They cannot be directly imported as C# controls. RoadPro has a native management page but the plugin itself runs inside AutoCAD.
- Web apps receive a single-use sign-in handoff. The desktop model uses the website's account, token-based requests, tester/availability checks, tool feed, and event endpoint. The account state is saved in the current preference store.
- Preferences include the last opened module, pinned sidebar, cached feed and check date, device ID, per-tool update choices, and start-with-Windows behavior. The folder manager's project configuration also has its own location.
- The current installer orchestrator detects installed products, downloads official artifacts, checks SHA-256, blocks updates to running applications, stages ZIP content safely, and rechecks installed versions. Existing documentation contains historical descriptions; validate current detection and installers against actual releases during Phase 1.
- Background checks default to every four hours; busy applications are retried later, and repeated version-specific failures stop automatic attempts.
- The old app includes tests, support logs, tours, keyboard shortcuts, tray, and automatic self-update. Existing tests and CLI probes are the migration reference, not a reason to assume Windows compatibility has already been verified for C#.

## 2. Governing requirements

1. Keep the same SurveyX Digital identity and existing API contracts. No new production database or authentication system is required for shell migration.
2. No loss of settings, file references, project templates, user documents, account access, saved web data, or existing standalone installations. Never migrate tokens to plaintext.
3. No disruptive update if a survey, export, install, AutoCAD session, or other unsaved work is active.
4. Native engineering libraries are independent of WinUI, browser code, and any proprietary CAD runtime. Use explicit types and units; verify all numerical results.
5. Offline-first local projects and calculations. Sign-in, updates, online maps and AI require connectivity where applicable; do not promise offline access to unconverted web tools.
6. No forced cloud upload of project files, coordinates, or AI history; cloud sync is optional and later.
7. UI accessibility, keyboard use, high-DPI displays, field laptops, touch/pen, light/dark/high-contrast, clear errors and progress are core requirements.
8. Keep current product release feeds, existing installers and website available until a separately approved production cutover.
9. Do not disable Windows security or bypass enterprise policies to make installation work. Introduce signed code and trusted publication instead.
10. Development phases should be reviewed in logical PRs, with focused tests continuously and expensive Windows builds at milestone gates.

## 3. Proposed technical stack and boundaries

| Area | Proposed decision |
|---|---|
| App language/runtime | C#, .NET 10 LTS with patched and pinned SDK; confirm exact compatible stable Windows App SDK in spike |
| UI | WinUI 3/XAML; SurveyX-branded Fluent controls, reusable resource dictionaries, responsive command surfaces |
| Pattern | MVVM using CommunityToolkit.Mvvm; dependency injection; immutable DTOs; async cancellation and progress |
| OS services | Windows APIs behind interfaces: registry, process, tray, dialogs, clipboard, notifications, file associations, startup |
| Local persistence | SQLite + Microsoft.Data.Sqlite; typed repositories, transactions, migration journal, integrity/backup workflows. Original files remain ordinary files |
| Embedded web | WinUI WebView2, shared environment where safe, isolated per-account profiles, explicit navigation and message rules |
| Native calculations | SurveyX.Engine packages in ordinary .NET projects; double precision with explicit units and error tolerances, stable numerical methods |
| Spatial geometry | Evaluate NetTopologySuite for planar geometry and a maintained PROJ binding/native integration for CRS transforms; verify licensing, grid files, coordinate-axis rules, deployment and offline behavior |
| Numerical methods | Evaluate Math.NET Numerics for linear algebra and adjustment; do not treat package results as authoritative without validation |
| Graphics | Evaluate Win2D/Direct2D for 2D plan view, accelerated geometry, hit-testing and overlays; use virtualization; choose 3D only after a real prototype |
| File I/O | Streaming CSV, Open XML-compatible Excel reader, KML/KMZ, GeoJSON; evaluate maintained DXF library, PDF report generator and licensing |
| Testing | xUnit, golden fixtures, property/regression tests, independent numerical reference vectors, targeted UI automation, clean-Windows installation checks |
| Observability | Structured local logs and ETW/performance traces; opt-in, redacted diagnostics through existing support channels |
| Packaging | Start with x64 per-user installer, existing NSIS distribution compatibility; benchmark framework-dependent vs self-contained .NET and Windows App SDK packaging. MSIX/Store optional later |
| Deployment | Signed application, installer and updater; signed release manifest, hash verification, anti-rollback rules and stable/beta feed separation |

Do not select a legacy framework simply because its control library is familiar. Do not introduce a large third-party UI/geometry library without confirming maintenance, licenses, numerical suitability, and x64 distribution. Use supported Windows versions as the product policy; verify WinUI runtime compatibility against actual OS editions. Windows 10 technical compatibility must not be represented as ongoing Microsoft security support. Add ARM64 after dependency and AutoCAD compatibility checks.

## 4. Architecture

```text
SurveyX.Toolkit.App                 WinUI 3 UI / composition root
  SurveyX.Toolkit.Presentation      ViewModels, navigation, design resources
  SurveyX.Toolkit.Application       use cases, commands, job queue, module catalog
  SurveyX.Toolkit.Contracts         DTOs, module interfaces, stable capability contracts
  SurveyX.Toolkit.Infrastructure    API clients, SQLite, file storage, logging
  SurveyX.Toolkit.Windows           registry, process, tray, shell, WebView2 adapters
  SurveyX.Toolkit.Migration         versioned Flutter settings import + verification
  SurveyX.Toolkit.Updater           separate minimal updater/bootstrapper
  SurveyX.Engine.Core               units, observations, precision, project conventions
  SurveyX.Engine.Coordinates        CRS, transforms, grids, geodesy
  SurveyX.Engine.Geometry           paths, polygons, triangulation, spatial validation
  SurveyX.Engine.Survey             traverse, levelling, adjustment, setting-out
  SurveyX.Engine.Roads              alignments, profile, corridors, cross-sections
  SurveyX.Engine.Terrain            TINs, contours, cut/fill, interpolation
  SurveyX.Engine.IO                 CSV, Excel, KML/KMZ, GeoJSON, DXF, reports
  SurveyX.Toolkit.Modules.*         native feature modules with explicit dependencies
  SurveyX.Toolkit.Tests.*           unit, contracts, Windows, numerical/performance
```

Dependency rules: UI -> application -> domain/engine; infrastructure implements interfaces declared inward. No engine imports a WinUI namespace, performs network calls, opens a dialog, writes project data directly or makes an AI request. Calculation requests take validated input, return results and diagnostics, and accept cancellation. API clients handle auth separately from UI. Optional module extensions start as built-in, versioned modules; arbitrary third-party DLL loading is not part of the initial release. Untrusted import parsing and resource-heavy jobs should run in bounded workers where appropriate.

### Shared project model

A local project contains a stable ID, name, workspace path, revision, coordinate reference system (CRS authority/code plus custom definition where necessary), horizontal and vertical units/datums, tolerances, observation metadata, named point sets, alignments, surfaces, and deliverables. Preserve original raw input files and use derived datasets rather than destructive editing. SQLite stores indexes, settings, history, import manifests, and working metadata. Document file formats with version fields, backup/import/export, and migration tooling; offer a portable project bundle later, with safe extraction and password/permissions considered separately.

### Jobs and data flow

Import -> inspect schema/units/CRS -> validate -> normalize -> immutable dataset snapshot -> engineering engine -> QA report -> preview -> explicit export. Record engine version, inputs/checksum, coordinate assumptions, units, tolerance, warnings, and output timestamp to make engineering results reproducible. Use bounded concurrency, streaming/chunking, cancellation tokens and progress; no heavy computation on the UI thread. Use a single installer/update job lease across application and tray processes. Autosave drafts atomically; record pending jobs with recovery states rather than silently re-running destructive jobs.

## 5. Native user experience

Create a distinct SurveyX visual language using a compact, high-legibility Fluent shell, consistent spacing and typography, restrained Mica-like surfaces where supported, opaque fallback for accessibility, and precise line icons. Prioritize working area and keyboard efficiency, not decorative glass everywhere.

- **Home:** continue a recent project, quick actions, pinned tools, available updates, diagnostics; show actual status rather than filler. Home loads from local cache before network requests.
- **Workspace:** collapsible left navigation for Projects, Points & Maps, Survey, Roads, Terrain, CAD/Exports, Apps, Jobs, Help and Settings; stable keyboard shortcuts and search. Open tools in tabs, preserve unsaved edits, prompt before closing them, and offer multi-window work later.
- **Project browser:** tree for source files, point sets, observations, alignments, surfaces and exports; filter and search. Import wizard validates rather than guessing units or CRS.
- **Engineering screen:** command bar; primary grid/canvas; inspector for selected entities; bottom job/task and validation panel; adjustable split panes, docking explored only with prototypes; clear empty states.
- **Point table:** sortable/filterable, virtualized, paste from Excel, clear units, coordinate format, copy/export, selection linking with plan view; never render every row at once.
- **2D plan view:** pan/zoom, layer tree, snapping, point selection, measurement, scale, north arrow and CRS indication; rendering precision and hit-testing at large coordinate magnitudes validated.
- **Native dialogs:** file open/save, confirmation for destructive operations, progress with pause/cancel where safe, accessible notifications and error details. Save and restore layout and session.
- **Settings:** theme, units and precision defaults, workspace location, privacy, account, update channel, automatic updates, diagnostics, keyboard shortcuts, and offline behavior.
- **Help:** context links to https://docs.surveyxdigital.com/ and relevant product guides. SurveyX AI is optional and network-limited, uses explicit context consent, no automatic file upload, and never substitutes for deterministic survey computations.

Accessibility QA: 100%, 125%, 150%, 200% scaling; keyboard-only flows, screen reader labels, readable contrast, high contrast mode, 1080p and smaller laptops, touch/pen, regional decimal separators and right-to-left where supported. Test native rendering alongside the old application with survey users.

## 6. Tool-by-tool migration matrix

| Existing tool | Initial WinUI parity | Native engineering evolution | Release condition |
|---|---|---|---|
| Excel to KML | Same embedded web app + standalone detection/open/update | C# CSV/Excel import, CRS transforms, rich KML/KMZ export, previews, batch jobs | Compare existing output and independently validate CRS results |
| Traverse & Level | Same embedded web app and standalone launch | Native observation editor, Bowditch/transit, level reduction, least-squares adjustment, residuals, covariance, closure reporting | Reference datasets, valid degeneracy handling and expert sign-off |
| Slope Calculator | Keep embedded app and installer integration | Native point/grade/ratio/angle conversions, LOS/section later | Unit-aware reference tests and edge cases |
| Auto Drafting | Launch maintained Flutter standalone/companion with safe account handoff; retain current embedded experience in stable Flutter if no acceptable integrated alternative exists | Port parsing, drawing model, templates, annotation/layer rules and DXF output into independent C# library, then native editor | No loss of templates or output fidelity; feature parity before replacing widget |
| Project Folder Manager | Launch existing standalone app; preserve shared config and project access; build migration adapter | Native project browser, templates, safe file operations, search, backup and audit trail | Round-trip equivalence, path validation, non-destructive import |
| RoadPro | Native management panel, AutoCAD detection, existing verified plugin install/open workflow | Independent C# road engine; optional version-specific AutoCAD .NET bridge in separate product with its own release | Real AutoCAD test matrix; no forced restart or policy weakening |

Do not attempt to host Flutter widgets directly in WinUI. A separate Flutter companion process or a user-visible standalone launch is a temporary compatibility mode, not equivalent embedded parity. Keep the original app available through that gap. Never assume all six standalone tools are written in Dart; investigate each source repo before changing it.

## 7. Development roadmap

Phases are dependency ordered; implementation effort and calendar estimates are intentionally not fixed before the architecture and compatibility spike. Every phase must include documentation, unit tests for touched behavior, reviewable changes, and a demonstrable acceptance result.

### Phase 01 — Inventory and reproducible baseline
- Freeze a reference commit, identify real stable release number, capture installer, API schemas, exact settings files, preferences, project storage, dependencies, tool features and old test fixtures. Track differences between history/docs and current code.
- Record screenshot/navigation flows, installers, sign-in including browser/email verification, offline mode, event reporting, tray, update behavior and known failures.
- Establish anonymized benchmark files and fixture projects, define test machines and measurement scripts.
- Deliver: feature-parity matrix, baseline data and risk register. Gate: every supported workflow maps to new work and regression evidence; no secrets or real survey files in fixtures.

### Phase 02 — WinUI compatibility and packaging spike
- Create experimental C# WinUI project in a protected migration branch (e.g. winui-next), not the Flutter release branch. Pin .NET 10 LTS SDK and tested stable Windows App SDK, NuGet lockfiles and Windows targeting.
- Prototype per-user install, self-contained vs framework-dependent runtime, WebView2 hosting, file pickers, tray, notifications and high-DPI window on clean machines. Test x64 first.
- Evaluate graphics, CRS binding, numerical and file libraries against licensing, deployment and minimum RAM/CPU.
- Gate: reproducible clean Windows build/launch with no Visual Studio required on target; critical dependencies and fallback decisions documented.

### Phase 03 — Modular foundation and test harness
- Set up solution projects as in Section 4, dependency injection, MVVM, configuration, service interfaces, typed errors, cancellation, time provider, and local structured logging.
- Define module descriptor (id, version, display name, capability, prerequisites, entry route, settings schema), engine result/warnings model, strongly typed unit/coordinate conventions, safe file interfaces.
- Port deterministic legacy fixtures to C# and add API-contract mocks and architecture boundary tests.
- Gate: engine builds/tests without WinUI or Windows-only references; native shell launches with mocked services.

### Phase 04 — Design system and command shell
- Develop typography, theme tokens, color, spacing, responsive navigation, command bar, search, tabs, route history, onboarding, keyboard map, split panels and accessible dialogs.
- Build real Home, settings, tools-status, progress and error screens backed by mock data first; save layout/theme without secrets.
- Gate: user approves distinctive design and keyboard/high-DPI/high-contrast review. UI thread stays responsive under simulated jobs.

### Phase 05 — Account and website contract parity
- Port existing account/sign-in, verification, browser handoff/polling, session expiry, offline account state, /api/toolkit/me, /api/toolkit/feed, /api/toolkit/event and single-use /api/toolkit/handoff behavior.
- Keep present identifiers and headers; robust DTO schema validation, timeout, cancellation, backoff with jitter on safe reads. Prevent retrying non-idempotent writes without an idempotency contract.
- Store credentials securely with Windows protected storage or DPAPI CurrentUser; keep logs token-free. Sign out clears local auth and matching browser session. Require re-authentication if migration cannot prove safe token validity.
- Gate: mocked and staging contract tests for valid login, expiry, verification, offline, denied user, server error, account switching and sign-out. Existing website and database behavior unchanged.

### Phase 06 — Local data, migration, recovery
- Add versioned SQLite migrations, transactions, backups, corruption detection, settings repositories and durable job state. Keep legacy prefs and AppData file paths documented; verify before migration rather than guessing.
- Create read-only inventory/import dry run; snapshot old settings; import preferences, device ID where allowed, app choices, folder references and update prefs into isolated native storage. Migrate credentials securely or ask for sign-in. Do not blindly copy WebView cookies or profile credentials.
- Preserve independent project folders, local files and templates. Re-run import idempotently; allow rollback without erasing old Flutter data. Lock shared external config edits during import if needed.
- Gate: clean start, representative upgraded accounts, corrupt/missing prefs, repeated migration, interrupted migration and rollback; no lost project files.

### Phase 07 — Tool detection and package manager
- Read HKCU and relevant registry views safely, recognize current and historical product exe names, detect actual install versions and AutoCAD prerequisites, enumerate manual installs without destructive guessing.
- Build feed cache, installed/latest discrepancy UI, download lifecycle and progress, safe allowlists and redirects, streaming SHA-256, Authenticode/manifest verification policy, path/size validation, zip-slip/zip-bomb protection.
- Launch only known approved install artifacts and arguments without shell interpolation. Block running tools, re-detect version post-install, report meaningful failure/Windows security policy and respect uninstall scope.
- Gate: mocked malicious feed, bad hash, URL redirect, malicious archive, interrupted download, busy process, unsuccessful installer and version mismatch tests; clean install/uninstall real tools in sandbox VM.

### Phase 08 — Updates, installer and Windows integration
- Port one-instance/tray/startup options, background update cadence and retries, automatic vs manual preference, notifications, next-check time and persistent version-specific failures.
- Side-by-side beta uses separate binary, installation location, config, IDs/channel as needed, startup and updater ownership. No stable release manifest changes; no two apps may install/update the same tool concurrently.
- Separate signed updater stages binaries, verifies signature/hash/target, waits for UI and jobs to close safely, swaps atomically where possible, checks health and rolls back last known good. Preserve stable per-user installation and allow cancel.
- Gate: fresh install, update N-1, repeated update, offline runtime missing, power interruption, uninstaller, busy app, rollback, Windows policy block and recovery tests. No elevation unless a documented product genuinely requires it and user consents. Obtain approved signing credentials before stable release.

### Phase 09 — Embedded web workspace compatibility
- Use WebView2 with specific approved SurveyX origins, explicit HTTPS rules, external browser for other destinations, no generic JS-to-native proxy, validated message origin and schemas, and minimal host API.
- Match existing app paths, one-use handoff, back/reload, downloads, file chooser, dropdowns, keyboard, pen, uploads, sign out and navigation. Handle unavailable runtime and web server without blocking shell.
- Lazily create views; preserve active unsaved input; cap warm views using idle policy, suspend only when safe and supported, restore with explicit user notice if discarded. Measure all browser child processes, not just UI memory.
- Gate: exact three apps load, sign-in works, flows and security tests pass, background view memory/load benchmark meets agreed budget; no auto-open all views on startup.

### Phase 10 — Flutter module bridge and RoadPro compatibility
- Explicit temporary launch/companion mode for Auto Drafting and Project Folder Manager; secure handoff, shared config compatibility, clear "opens separately" indication where applicable, no hidden full Flutter reload.
- Port RoadPro panel, AutoCAD version detection, bundle manager and diagnostics. Retain existing plugin mechanism, identify duplicate legacy installation, do not weaken AutoCAD trust or auto-kill active AutoCAD.
- Gate: all six tools reachable, official installers unaffected, realistic AutoCAD integration tested on supported real environment; remaining embedded feature gaps listed and blocked from an unconditional production replacement.

### Phase 11 — Native project workspace
- Project creation/open/import, file tree and history, local project schema, file templates, relative references, snapshots and autosave, project search and recent work, workspace tabs, job center.
- Data model stores CRS/units, vertical datum, provenance, point sets, observations, alignments, surfaces and deliverable metadata. Project folder management: validate user paths, handle symlinks/reparse points safely, no broad delete, no overwrite without confirmation.
- Port Project Folder Manager behavior and support historical config format as non-destructive migration.
- Gate: project open/save/reopen, conflict/permission/corruption tests, template equivalence and backups restore on clean machine.

### Phase 12 — Engineering engine core and QA
- Implement typed distance/angle/area/volume units, coordinate conventions, error and tolerance policies, finite/overflow checks, numeric stability, reproducible result metadata and schema versions.
- Core geometry includes distances, bearings, angles, intersections, bounds, polygon area, topology validation, point selection; robust precision for large eastings/northings and nearly collinear inputs.
- Establish independently authored reference datasets, dimensional analysis, symmetry/round-trip properties and documented limits. Results carry warnings, assumptions and confidence based on input completeness, not AI.
- Gate: reviewed numerical tests (including degenerate inputs, NaN/Infinity, duplicate points, locale/rounding); no generic tolerance that masks CRS or survey errors.

### Phase 13 — Coordinate and geodesy engine
- EPSG authority catalog and custom CRS, explicit axis order, WGS84/projected transformations, UTM zones and hemisphere, datum transformations with grid-file management, geodesic distance and bearings, horizontal vs vertical references and local coordinate systems.
- Evaluate PROJ binding, licensing and native DLL packaging, offline required grid coverage, compatibility with source definitions. Reject unsupported/missing transformations instead of silently treating them as identity; flag approximations and check area of use.
- Expose batch transforms, audit report, coordinate preview and control-point comparison; preserve original datum and elevation.
- Gate: independent known control coordinates, round trips, high latitude, zone edges, date line, custom CRS, wrong axis order, missing grid, mismatched vertical datum and 100k+ batch performance.

### Phase 14 — File processing and interoperable export
- Streaming CSV/TSV, Excel workbook/sheet selection, column mapping, numeric/localized fields, coordinate parsing, duplicate/null diagnostics. Never evaluate spreadsheet formulas or macros; report missing cached values.
- KML/KMZ with placemarks, polylines, polygons, attributes and styling; GeoJSON with documented CRS convention; DXF entity/layer validation; PDF reports with units, input provenance, closure and warnings.
- Native export preview, batch queue, atomic outputs, safe generated names, cancellation and no overwrite by default. Sensitive data stays local.
- Gate: import/export compatibility fixtures, Excel multi-sheet/large malformed files, ZIP limits, CSV formula-injection protection on exported text, independent viewer checks and reproducible output.

### Phase 15 — Native surveying tools
- Slope from rise/run and coordinates; ratios, percentages, degrees and sign conventions. Bearing, distance, area, coordinate conversion, setting-out, intersection and resection where well-defined.
- Traverse with observation types, closure checks, Bowditch and transit adjustment, residuals, reports. Level books support rise/fall and HI with arithmetic consistency, benchmark data, misclosure and clearly specified tolerance standards.
- Least-squares engine with weighted observations, constraints, residuals, rank deficiency, degrees of freedom and covariance where mathematically appropriate. Keep 2D/3D assumptions explicit. Never infer field accuracy from residual alone.
- Gate: compare known hand-worked examples and independent reference implementations, review statistical assumptions and edge cases, verify native output against old tools where definitions align.

### Phase 16 — Plan view, spatial graphics and data editor
- Virtualized point tables; selection and editing with undo/redo, layer visibility, symbols, labels, spatial index and canvas hit-test. View transform preserves precision at large coordinates. Batch edits validate and preview.
- Pan/zoom, snapping, scale, north, distance and area tools, overview; local vector rendering first. Optional online basemaps require provider terms and clear network behavior; state when maps are unavailable.
- Prototype rendering with Win2D/Direct2D; measure input-to-frame latency, memory, frame pacing, 100k+ points and low-powered integrated GPUs. Add level-of-detail and spatial culling before GPU complexity.
- Gate: benchmark and accessibility; no lost edits, UI responsive while worker imports/computes; test 100k and 1M point datasets at appropriate levels of detail.

### Phase 17 — Native CAD and Auto Drafting
- Port existing AutoDraftView functionality by documenting its independent engine, input mapping, units, drawing options, text annotations, symbols, labels, layers, blocks, templates and exports. Protect existing templates with import adapters.
- Implement drawing-domain entities independent of viewer/CAD runtime; render preview, apply style rules, generate DXF, validate entity references and geometry. CAD integration uses optional adapters, not AutoCAD in Toolkit UI process.
- Evaluate DWG only with authorized SDK/licensing. Do not promise arbitrary DWG reading/writing in early releases.
- Gate: golden drawings and field workflow comparisons, independent CAD open/visual review; parity with maintained Auto Drafting before retiring companion mode.

### Phase 18 — Road design engine
- Horizontal alignment geometry (tangents, circular curves, candidate spiral support), station equation policy, chainage/offset, setting-out, coordinates-to-station projection, checks for discontinuities.
- Vertical profiles and parabolic curves, grade and level interpolation, crest/sag high/low points, profile and cross-section outputs, configurable superelevation templates subject to documented local design standards.
- Corridor/reference surface and quantity hooks, CSV/DXF/report workflows, optional versioned AutoCAD adapter. Keep engineering standard and design input decisions explicit.
- Gate: independent design examples, continuity/tangency, chainage reversal, curve extremes and invalid alignments. Professional verification required for design use.

### Phase 19 — Terrain and earthworks
- Import surveyed points/breaklines; prototype TIN and spatial indexes, contours, spot levels, profile extraction, grid sections. Validate duplicates, holes, breakline constraints, bounds, interpolation assumptions and no-data zones.
- Surface-to-surface and cross-section volume methods with documented extents, units, cut/fill signs, shrink/swell inputs, uncertainty and no extrapolation unless explicitly selected. Produce comparison and QA reports.
- Begin with manageable datasets, use streaming and tiled/LOD rendering for massive surfaces. Preserve raw data and version all surface edits.
- Gate: benchmark known geometric volumes, flat/tilted surfaces, overlap/holes, reproducible triangulation, real expert-reviewed dataset and resource budgets.

### Phase 20 — Workflow automation, reports and optional AI
- Batch pipelines with explicit input/output folders, templates, job checkpoints and dry-run. Add structured reporting, repeatable export presets, user-approved file actions and local audit.
- Connect contextual docs, searchable help, optional SurveyX AI through supported services. AI may explain steps and call existing verified deterministic engines only through narrow validated contracts; do not let generated answers silently control project edits or overwrite exports. No file/task context shared without consent.
- Optional cloud sync and collaboration are separate opt-in programs with conflict resolution, encryption/privacy review, and existing account API contracts. Local projects operate without cloud storage.
- Gate: repeatable batch run, cancellation and recovery, privacy and permission tests; optional network features fail gracefully.

### Phase 21 — Performance, security and regression release gate
- Complete trace-guided optimization: startup, memory, UI responsiveness, GC allocation, WebView process utilization, I/O, CPU-heavy transforms/adjustment, graphics and battery. Measure native and Flutter under identical inputs/hardware and release configurations.
- Dependency and license inventory/SBOM, vulnerability review, threat model, signed supply-chain artifacts, installer security, WebView origin and input validation, redacted diagnostics.
- Run full functional parity matrix, clean/upgraded Windows tests, supported OS/DPI/accessibility, failure injection and numerical regression. Test Windows policy restrictions and no-admin delivery.
- Gate: all critical issues fixed, no regression in essential workflows, numbers and benchmarks reviewed. Blocking bugs prevent release. Do not claim platform is faster before measurements.

### Phase 22 — Controlled beta, cutover and lifecycle
- Publish a separate signed beta build with isolated feed, installer identity/settings and stable app retained. Use internal team then opt-in testers; monitor privacy-safe metrics, crash reports, migration failures and tool parity.
- Roll out in stages (internal -> small voluntary cohort -> wider cohort -> stable only after acceptance). Stop rollout for data loss, security issue, numerical error, login/update failure or threshold regression. Stable fallback and previous signed installer always available.
- Perform stable migration consent and backup; switch website download/feed only after owner approval and verified major-release migration. Update user docs and support articles. Keep legacy build supported for a transition period with defined retirement criteria.
- Gate: no unresolved critical incidents, approved release notes, support runbook, rollback drill, real user acceptance, stable support owner, documented retention. Maintain independent module release cadence and .NET/Windows App SDK patch servicing.

## 8. Performance benchmark protocol and proposed budgets

These are **targets**, not measured results. Finalize thresholds after Phase 1, using exactly the same input fixture, machine, OS, power mode and release mode; measure the whole process tree including WebView2. Prefer repeated runs (10+ for startup scenarios, more for p95) with recorded cache state, median/p95 and raw logs. Compare on a 4-core/8 GB reference field laptop with SSD and integrated graphics, and a modern 8-core/16 GB reference device; validate a lower-spec machine if actual users require it.

| Metric | Proposed target |
|---|---|
| Cold launch to usable Home (offline cache) | median <=2 s; p95 <=3 s or at least 25% improvement over measured Flutter baseline if reference machine needs budget adjustment |
| Warm launch / resume | <=1 s median on reference SSD |
| Shell memory, no active web module | <=200 MB total private working set or >=20% improvement vs baseline; measure real runtime overhead |
| Web workspace memory | record per active and inactive view + shared processes; <= baseline at equal loaded tools; no leaked views after 20 open/close cycles |
| Workspace selection / native navigation | p95 <=150 ms to responsive shell; web load latency tracked independently |
| Cancellation and progress | cancellation acknowledgement <=250 ms, cooperative termination where safe; no partial commits |
| Table/canvas | responsive virtualized navigation on 100k points; 60 fps target for typical supported scenes with p95 frame time measured; use LOD at 1M |
| CSV transform/export | 100k and 1M records, record throughput and peak memory; seek >=25% throughput improvement vs comparable existing workflow where applicable |
| Installer reliability | zero hash/signature bypass, no force-close of active work, verified post-install state; clean upgrade/rollback succeeds for supported configurations |
| Engineering correctness | all approved independent reference cases pass explicit tolerances; precision thresholds are method/CRS specific |
| Stability | zero critical data loss, auth/security or engineering errors in release gates; beta crash-free goal >=99.5% of measured sessions where consent permits |

Capture time-to-first-paint and time-to-interaction separately; do not trade startup savings for delayed usability. Use EventPipe/dotnet-trace and Windows Performance Recorder/Analyzer; profile actual deployment build. Avoid indiscriminate Native AOT or trimming where XAML, COM, WebView2, reflection or plugin libraries require compatibility. Measure ReadyToRun only after functional tests. Preserve deterministic floating-point semantics; performance optimizations need their own numerical regression tests.

## 9. Testing, risk and recovery

| Risk | Mitigation / release blocker |
|---|---|
| Loss of Flutter embedded functionality | Keep stable Flutter; temporary separate launch; native port with verified parity |
| Upgrade deletes user data | Read-only import, snapshot, isolated storage, rollback; never remove standalone app data |
| WebView2 dominates memory/startup | lazy creation, suspend safely, resource budgets, bounded active views; benchmark process tree |
| Web application login/security divergence | existing handoff contract tests, allowlisted origins, scoped credentials, no plaintext or generic native exposure |
| Installer or updater tampering | TLS, trusted signed manifest and artifacts, verified hashes, constrained targets, anti-downgrade policy, safe rollback |
| Windows runtime or policies | clean machine and enterprise-policy tests; signed installer; supported config and runtime prerequisites |
| Native engine returns incorrect survey results | separate deterministic engine, reference tests, explicit uncertainty and professional review |
| Third-party library licensing/deploy failure | dependency spike, SBOM, recorded licenses, version locks, fallback design |
| Web/desktop API drift | contract tests, backward-compatible API changes only, feature flags for rollout |
| Incompatible project/CRS data | versioned format, metadata/no silent assumptions, migration import reports |
| Unbounded native plugin execution | built-in module registry first; signed packages, explicit permissions and isolated workers before public SDK |
| Excessive rewrite cost | stage parity first, release gates, native upgrades module-by-module |

Minimum CI: per-PR compile and deterministic unit/contract tests on appropriate runners; targeted platform integration tests when Windows code changes; full clean-VM install/upgrade/uninstall/rollback, screenshot accessibility and performance tests at milestone gates. Use CI caches and path-based triggers to conserve GitHub Actions capacity rather than disable important validation. Retain test logs, checksums and fixtures without customer files or secrets. Use test doubles for website requests and installers until staging is explicitly available. Keep the existing stable release workflow isolated until cutover.

## 10. Recommended milestone and release order

| Milestone | Phases | User-visible deliverable |
|---|---|---|
| A: architecture proven | 01–03 | Reproducible WinUI developer build, compatibility decisions, parity matrix |
| B: native shell | 04–06 | Professional UI, genuine account and settings migration |
| C: replacement-ready beta shell | 07–10 | Safe package manager, updates, tray, 3 embedded web apps, compatibility launch for remaining tools |
| D: engineering foundation | 11–14 | Local projects, calculation/CRS libraries, native data import/export |
| E: surveying workspace | 15–16 | Native calculators, observation/point editor, spatial preview |
| F: advanced modules | 17–19 | Native drafting, roads and terrain engines validated separately |
| G: production readiness | 20–22 | Automation/help, full regression, signed beta and controlled rollout |

Milestone C is an internal/opt-in beta unless the parity and migration gates are satisfied; a full native product launch should not wait for every speculative advanced module once parity is independently met. A later release may ship Phase 18 or 19 individually after the appropriate accuracy gates. Do not delete production Flutter until stable replacement and recovery criteria are satisfied.

## 11. First implementation PR (recommended)

1. Confirm default branch/actual latest release, create migration branch, record the exact Flutter reference revision, preserve remote release actions.
2. Add phase map and parity inventory, Windows prerequisites and architectural decision records (ADR: framework, deployment, credential storage, module boundaries).
3. Add minimal C# solution and WinUI app scaffold with a SurveyX-specific shell and two placeholder module interfaces; no fake tool implementation or replacement of production binaries.
4. Add unit/contract test project and Windows build instructions. Collect baseline from actual machines and a minimal packaged/unpackaged spike.
5. Report evidence and decision on dependency versions, runtime, signing path, and the next phase. Merge only once reviewed; do not publish.

## 12. Source references

Repository source (current main as inspected):
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/README.md
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/pubspec.yaml
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/main.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/docs/PLAN.md
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/docs/TOOLS.md
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/workspace/apps.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/workspace/workspace_shell.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/workspace/app_view.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/account/account.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/account/api.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/state/store.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/toolkit/installer.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/update/auto_update.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/lib/src/update/background.dart
- https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/main/installer/installer.nsi

Microsoft primary documentation, checked December 18, 2026:
- .NET support lifecycle: https://dotnet.microsoft.com/en-us/platform/support/policy
- Windows App SDK release channels: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/release-channels
- Windows App SDK and supported Windows releases: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/support
- Unpackaged WinUI desktop distribution: https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/unpackage-winui-app
- Windows App SDK deployment overview: https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/deploy-overview
- WebView2 security guidance: https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security

**Open decisions:** Exact SDK/library versions and signing arrangement; supported hardware and Windows OS tiers; release version/channel naming; native module priority after parity; performance targets after baseline; whether to offer cloud collaboration in the future. These are proposals, not implementation results. No baseline measurements, migration experiments, native engine tests or production deployment have yet been run.
