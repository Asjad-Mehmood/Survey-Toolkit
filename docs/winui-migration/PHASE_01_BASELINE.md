# Phase 01 — Frozen Flutter baseline and migration readiness

**Date:** 2026-12-18  
**Status:** Source audit and reproducible synthetic fixtures implemented; actual Windows benchmark capture and installed-release verification pending. Do not mark Phase 01 complete before the final gate below.  
**Migration branch:** `winui-next`  
**Reference commit:** [fb707bb2e7c95da1d44dcfb4f6c2c50cb67750c8](https://github.com/Asjad-Mehmood/Survey-Toolkit/commit/fb707bb2e7c95da1d44dcfb4f6c2c50cb67750c8) (2026-12-13, download cleanup and error message). Read sources at this exact revision, not at moving main.  
**Plan:** [22-phase migration master plan](MASTER_PLAN.md)

## 1. Scope and baseline facts

This is preparation for a native Windows platform, not a Flutter-to-C# line-by-line port. The currently published Toolkit and independent tools remain available. No binaries, website APIs, production DB, release workflows, installer ownership or manifests are changed in Phase 01.

- Flutter 3.47.7; Dart SDK constraint ^3.13.5; Windows runner C++17/CMake. The root pubspec version 0.1.0+1 is **not** the published application version; APP_VERSION is supplied during the release build.
- [Release-tag source v1.2.0](https://github.com/Asjad-Mehmood/Survey-Toolkit/blob/v1.2.0/docs/releases/v1.2.0.md) is verified to exist. This is a documented release reference, **not confirmation of the latest published complete release**. The latest GitHub release metadata, corresponding installer, latest.json SHA-256 and exact installed Windows baseline version remain unverified.
- Release workflow currently accepts only v0.* and v1.* tags, and validates versions beginning with 0 or 1. Do not reuse this workflow to publish a native major version; create separately reviewed beta/stable release controls later.
- Flutter pubspec pins Auto Drafting at 16252943dbd01e14f666a2d2858f58e063a9d8b4 and Project Folder Manager at fe40fa4fe84f64d2400f11d8c35cfa844f994f56. Their private repositories require the existing dependency-read credentials when building Flutter. Do not copy credentials into documents, history or new CI diagnostics.
- WebView2 plugin is a local vendor fork, including custom input/dropdown behavior. A migration must re-test those flows rather than assume a native WebView2 control automatically resolves them.
- On current source the feed has **six** built-in tools. Historical README and TOOLS documents were written at different release stages and are not authoritative for newer behavior.

## 2. Feature parity inventory

Every row is a mandatory regression case except explicitly future functionality; all are source-audited, runtime testing remains pending. Phases refer to MASTER_PLAN.

| ID | Existing workflow | Evidence / acceptance requirement | Target phase |
|---|---|---|---|
| UI-01 | Home with detected vs latest versions, status, install, update, remove, activity | Same six tool cards and state, meaningful offline and errors; no disabled-looking button without feedback | 04,07 |
| UI-02 | Sidebar compact/pinned mode, last app restore, Ctrl+1–7, Ctrl+, | Navigation, keyboard focus, restore and unsaved work, theme and high DPI | 04,06 |
| UI-03 | Help/F1, tour, shortcuts, release notes, support/logs, licenses, community invitation | Functional help links, opt-in dialogs, redacted safe report | 04,20 |
| UI-04 | Light/dark/system theme; guided tour/version behavior | Theme persistence, accessibility, no dialog deadlocks | 04,06 |
| AUTH-01 | Email/password sign in, signup, email challenge, resend, forgot password | Equivalent responses, validation and errors without logging credentials | 05 |
| AUTH-02 | Browser/device sign in, poll until approved, expiry/denial | Scoped one-time code, cancellation, origin checks, timeout | 05 |
| AUTH-03 | Token restore, cached account state, /me permission and offline fallback | 401 clears sign-in, correct user isolation, no unauthorized access | 05,06 |
| AUTH-04 | Standalone app code and embedded web handoff, logout | Existing CLI compatibility and safe code handling; browser cookies cleared on logout | 05,09,10 |
| STATE-01 | Persist theme, sidebar, last app, feed, update mode, PC identity, activity, blocked versions | Idempotent read-only import, explicit backup/rollback, secure token store or re-auth | 06 |
| PKG-01 | Feed schema 1, official download, cached and built-in catalog | Invalid feed/URL/hash blocked; offline shows known data | 07 |
| PKG-02 | Detect/install/update/uninstall and post-install re-detect | Safe package paths, exit code and installed version; wrong hash and malicious archive refused | 07 |
| PKG-03 | Download failure cleanup and readable error | No abandoned partial file; successful retry; network failure distinguished from policy | 07 |
| PKG-04 | Installed tool already running, auto installer might open program | Wait instead of force-close; /S /NOLAUNCH only if explicitly validated by package metadata | 07–08 |
| PKG-05 | RoadPro AutoCAD bundle and manual legacy Folder Manager detection | Preserve old config, version, prerequisite and removals; actual AutoCAD compatibility test | 07,10 |
| UPDATE-01 | Self-update, latest.json with version/hash, two required assets | Signed native update, staged health check and rollback; beta channel isolation | 08 |
| UPDATE-02 | Automatic or Ask me, 4-hour checks with 30-minute busy retry, max 3 failures | Persistent version-specific block/retry; never auto-install absent tools | 08 |
| WIN-01 | Notification tray, start with Windows, exit vs minimize, one-instance behavior | Native tray and startup, separate beta registration, no shared installer races | 08 |
| WIN-02 | Per-user installer, shortcuts, app registration, independent uninstall | Clean install, upgrade/rollback; preserve standalone installations and settings | 08 |
| WEB-01 | Excel to KML /app; Traverse & Level /traverse/app; Slope /slope-calculation/app | Embedded pages, single-use account handoff, back/reload, external links, downloads, file input, selection, pen | 09 |
| WEB-02 | Keep opened views alive, restore last workspace, warmup | Preserve edits; lazy allocation; no silent eviction of active work; compare full browser process tree | 09 |
| TOOL-01 | Embedded Auto Drafting Flutter widget; standalone installer | Temporary standalone/companion mode is not full embedded parity; final C# native module with equivalent templates/outputs | 10,17 |
| TOOL-02 | Embedded Project Folder Manager Flutter widget; standalone settings and older zip | Temporary standalone mode; native workspace and migration, preserve project folders/templates | 10,11 |
| TOOL-03 | RoadPro management view, AutoCAD actual plugin | Same bundle workflow and launch; genuine AutoCAD test before release | 10,18 |
| DIAG-01 | Crash logging, report problem, installer activity and device events | Useful redacted diagnostics; no passwords/token/project coordinates in logs; respect privacy settings | 05,07,20 |
| QA-01 | CLI test commands and real Windows integration probe | Preserve compatible output in C# or explicitly version adapter with legacy support | 03,07–10,21 |

## 3. Product identity, installers and compatibility

The built-in catalog and Windows check script are the initial contract. Dynamic feed may give updated values; verify each actual release on a disposable Windows VM before porting installer behavior.

| Tool ID | Workspace mode today | Detector / install |
|---|---|---|
| excel-to-kml | WebView2 + standalone | HKCU uninstall ExcelToKMLPro; ExcelToKML.exe or legacy ExcelToKMLPro.exe; NSIS |
| traverse | WebView2 + standalone | TraversePro registry; TraverseLevel.exe or TraversePro.exe; NSIS |
| slope | WebView2 + standalone | SlopeCalculator registry; SlopeCalculator.exe; NSIS |
| folder-manager | Embedded Flutter + standalone | ProjectFolderManager registry/EXE; older ZIP/.hta and retained configuration |
| auto-draft | Embedded Flutter + standalone | AutoDraft registry; AutoDraft.exe; NSIS |
| roadpro | Flutter management page; actual AutoCAD plugin | RoadPro.bundle in per-user Autodesk ApplicationPlugins; RoadPro.lsp, RP_PAVER.pat, README.txt |

Legacy product launch integration: Excel to KML, Traverse, Slope and Auto Drafting may receive single-use app-code; authenticate through the existing account service, not raw token transfer. Do not disable Windows security or AutoCAD trusted-path checks. Reconfirm supported AutoCAD versions on real machines (site/history/source descriptions differ).

## 4. API contract inventory

Source client, not live server tests. Retain HTTP semantics, request headers and path contracts; snapshot schema fixtures in Phase 03 and verify staging / backward compatibility in Phase 05. No live credential or mutation requests were sent in this audit.

Base: https://www.surveyxdigital.com; diagnostic/staging override is currently API_BASE at Flutter compile time. Headers: Accept JSON, X-App-Name toolkit, X-App-Platform windows, X-App-Version, Authorization Bearer where appropriate; Content-Type JSON on body. Current request timeout is 25 seconds. Preserve flat string or structured provider error messages; do not expose raw secrets.

| Verb + route | Client input and outputs to preserve |
|---|---|
| GET /api/auth/me | Authenticated restore, user object; unauthorized clears account |
| POST /api/auth/login | email, password; user/token or verifyRequired + challenge + sentTo |
| POST /api/auth/register | name, email, password, optional organization; same verification flow |
| POST /api/auth/verify-email | challenge, code; signed-in user/token |
| POST /api/auth/resend-verify | challenge; refreshed challenge and sentTo |
| POST /api/auth/forgot-password | email; success/error |
| POST /api/auth/device/start | app = Survey Toolkit; browser code, poll token and URL |
| POST /api/auth/device/poll | poll; user/token on success, expired/denied fail, otherwise pending |
| POST /api/auth/logout | authenticated, clears client state regardless of network failure |
| GET /api/toolkit/me | tester boolean (availability field retained even when public), optional message |
| GET /api/toolkit/feed | schema=1, generated, tools[] |
| POST /api/toolkit/event | authenticated device ID, hostname, Windows, toolkit version, tool versions, events; investigate privacy and event idempotency |
| POST /api/toolkit/handoff | next route; single-use same-origin handoff URL |
| POST /api/toolkit/app-code | app ID; 64 lower-case hexadecimal one-use code; null fallback |

Tool entry: id/name/platform/page/install; optional webApp/version/released/notes/download/problems. Download includes URL, filename, nullable size, 64 hex SHA-256. Install kinds currently installer/autocad-bundle/zip, registryKey/exe/opensAfterSilentInstall/quietArgs/files/keep/main/needs. Do not accept arbitrary feed commands or URLs. Internal identifiers above remain stable. Existing client permits SurveyX/current and legacy domains for sites, specific auth hosts and approved GitHub releases; tighten in native implementation with explicit origin and safe redirect validation.

## 5. Persistent state and local migration inventory

Read-only identification, no real user files accessed.

| State / real location | Migration behavior |
|---|---|
| %APPDATA%\Excel to KML\Survey Toolkit — Flutter SharedPreferences (actual file format/name to inspect in Phase 06) | Preserve old source; import allowlisted keys only; backup before import |
| Prefix toolkit.; account JSON (token, user, beta state) | Potentially sensitive account data; don't duplicate/print; DPAPI CurrentUser or secure equivalent after validity check, else re-authenticate |
| toolkit.settings, toolkit.workspace-last, toolkit.sidebar-pinned | Import theme/navigation state if valid |
| toolkit.feed, toolkit.checked, toolkit.device, toolkit.windows-blocked, toolkit.activity, toolkit.updates, toolkit.folder-manager-folder | Import validated metadata with schema and safe size limits; don't treat cached permission or stale versions as live |
| sx.community.intro and guided tour/version metadata | Preserve preferences; verify exact remaining keys in migration spike |
| %LOCALAPPDATA%\Survey Toolkit\Program | Current production binary path; never overwrite for beta |
| %LOCALAPPDATA%\Survey Toolkit\WebView | Browser profile contains cookies/local data; never blindly copy; use isolated beta profile, preserve old data |
| %LOCALAPPDATA%\Survey Toolkit\downloads, toolkit.log and rotated log | Omit transient files; redact local logs; never include real paths in issue fixtures |
| %LOCALAPPDATA%\Survey Toolkit\apps\Project Folder Manager\Project_Folder_Manager_config.txt | Retain legacy config even on uninstall; inspect native/shared project settings adapter |
| %APPDATA%\Excel to KML\Project Folder Manager (historical tool documentation) | Verify standalone/shared config before import; preserve original and current project files |
| HKCU\Software\Microsoft\Windows\CurrentVersion\Run, SurveyToolkit | Isolate beta startup registration, never replace production until approved |
| HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\SurveyToolkit and HKCU\Software\SurveyToolkit | Preserve production installer identity; separate beta identity and path |

Legacy uninstall removes web/profile/store/logs; do **not** use the production uninstaller as a migration step. Both versions must avoid competing installation jobs; beta package operations stay disabled until an interprocess lease and isolation test exists.

## 6. Existing QA and release workflows

- `.github/workflows/check.yml` runs Flutter format, analyze, tests on Linux, plus Windows release build, scrolling and actual installer smoke checks. It triggers on pull requests and pushes to main. Do not modify or invoke expensive Windows runs merely to publish these phase-one files. Use current stable checks during parity and stably pin source. Do not claim a full test count without rerunning the pinned suite.
- `tool/windows_check.ps1` tests actual tool downloads/hash, install/update/uninstall, version detection, incorrect hash, running app block, background checks, startup/tray, app-code output and settings retention. It changes software on its test PC: run **only in disposable Windows VM**.
- `tool/scroll_check.ps1` verifies WebView scrolling; preserve it and design future native UI automation.
- Existing CLI: --detect; --install/--uninstall with --feed and --result; --auto-update and --ask; --start-with-windows; --app-code; preview flags. Keep response JSON/exit semantics and document exact CLI in Phase 03.
- Release-tag workflow expects latest.json + SurveyToolkit-Setup.exe; existing updater selects non-draft releases having both assets. Native beta must not enter that feed or present a stable auto-update candidate.

Sources: [pinned tree](https://github.com/Asjad-Mehmood/Survey-Toolkit/tree/fb707bb2e7c95da1d44dcfb4f6c2c50cb67750c8), especially pubspec.yaml; lib/main.dart; lib/src/account/{api,account}.dart; lib/src/state/store.dart; lib/src/toolkit/{feed,detect,installer,toolkit_model}.dart; lib/src/update/{background,auto_update,update_prefs,update_check}.dart; lib/src/workspace/{apps,workspace_shell,app_view}.dart; lib/src/cli.dart; installer/installer.nsi; both CI workflows and tool/windows_check.ps1.

## 7. Reproduction harness

Use [winui_baseline.py](../../tool/winui_baseline.py) (Python >=3.10; standard library only) on an isolated development/test machine:

```powershell
python tool/winui_baseline.py fixtures .\benchmark-data
python tool/winui_baseline.py verify .\benchmark-data
python -m unittest discover -s tool -p test_winui_baseline.py -v
```

The generated CSVs are invented EPSG:32643 UTM 43N eastings/northings in metres with synthetic elevations and no real vertical datum. They are for throughput/rendering, **not reference survey accuracy**. The tool refuses to overwrite an existing directory. All rows have deterministic coordinates, stable ordering, ASCII encoding with LF line endings, and SHA-256 manifest. Use the same test files across Flutter and WinUI.

| Dataset | Rows | Bytes | SHA-256 |
|---|---:|---:|---|
| points-1000.csv | 1000 | 50041 | f5e07b28ef5b9a00e3330cf1eee26cd91833d54df1f485b25642f7af16bd6229 |
| points-100000.csv | 100000 | 5000041 | fb9bc4d7662dd33c62bee53b9984ce46f5b12420cbac1289075785c3e3598238 |
| points-1000000.csv | 1000000 | 50000041 | 5f668522289977cc61decf88d650f3bff6f67d4d2ccb87bfde23bcde95418ef7 |

Recorded validation in Linux development environment: **10 Python unit tests pass; all 3 generated datasets (1,101,000 rows) re-read and verified**, including input validation, deterministic equality, corruption, path traversal, overwrite refusal, benchmark grouping, sample duplicate detection and statistics. These are benchmark tooling tests, not Windows Toolkit or .NET engine tests.

See [benchmark capture protocol](BENCHMARK_PROTOCOL.md) for measuring on actual hardware and producing JSON statistics. No real startup, memory, FPS, or calculation-speed figures were obtained in Phase 01 yet.

## 8. Risk register and gates

| Risk | Priority | Mitigation / accountable phase |
|---|---|---|
| Native shell loses Flutter-only views | Critical | stable available; standalone launch parity gap then native port (10,11,17) |
| Current uninstall deletes account/profile | Critical | protect existing data; non-destructive migration (06,08) |
| Legacy updater selects beta, two installers race | Critical | separate feeds/IDs and interprocess lease (07,08) |
| Signed release and OS policy blockers | High | code signing path and clean Windows policy tests (02,08) |
| C# vs Flutter performance incorrectly compared | High | same hardware/input/build profile, WebView children counted (01,21) |
| Native Windows SDK dependencies and OS floor | High | clean WinUI spike; x64 first (02) |
| Geometry engine accuracy | Critical | independent golden cases and explicit units/CRS (12–19) |
| Account/token or web navigation exposure | Critical | DPAPI, scoped handoff; no generic web-native bridge (05,09) |
| Legacy docs stale or inconsistent release evidence | High | reference specific commit, actual release artifacts/metadata before comparison (01,07) |

### Completion gate

- [x] Freeze exact Flutter reference and add migration master plan.
- [x] Inventory six product IDs and mandatory shell, auth, data, update, installer, web and diagnostic workflows.
- [x] Map compatibility gaps, API client contracts, migration locations, CI and release constraints.
- [x] Build, test and verify deterministic synthetic datasets and comparison statistics tooling.
- [x] Define repeatable Windows benchmark and privacy protocol.
- [ ] Retrieve actual latest completed public release metadata, manifest and installer hash; record installed executable version (if different, record both source and released baselines).
- [ ] Capture clean Windows 10/11 where supported and target Windows 11 field laptop reference runs; execute the existing Windows smoke matrix and store redacted evidence.
- [ ] Confirm exact SharedPreferences format and independent product configs using expendable test profiles; capture screenshots of existing flows (test account only).
- [ ] Fill real measured baseline and accept scope with product owner. Phase 02 experiments may proceed in parallel only without claiming parity/release readiness.

**No production app or website was modified.** The master plan and these files live on the migration branch; no public installer and no stable update is released.
