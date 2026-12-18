# Phase 07 — Tool detection and package manager

**Status:** Initial read-only inventory rules, native Windows adapter, explicit scan controls and synthetic tests implemented. 152 tests passed; both Windows build modes and offline Tools page construction passed. Release validation, offline cache, streaming download/staging and bounded RoadPro archive inspection implemented; single foundation CI passed (157 tests, zero errors/warnings); Windows preview build is tracked separately. Package execution remains disabled.

## Audited source contract

The fixed rules come from [pinned legacy source](https://github.com/Asjad-Mehmood/Survey-Toolkit/tree/fb707bb2e7c95da1d44dcfb4f6c2c50cb67750c8), specifically `lib/src/toolkit/detect.dart`, `feed.dart`, `installer.dart` and `toolkit_model.dart`. Use verified built-in identifiers, not keys, paths, executable names or commands supplied by a network feed.

| Tool | Registry uninstall key | Known executable(s) / legacy evidence |
|---|---|---|
| Excel to KML | ExcelToKMLPro | ExcelToKML.exe, ExcelToKMLPro.exe |
| Traverse & Level | TraversePro | TraverseLevel.exe, TraversePro.exe |
| Slope Calculator | SlopeCalculator | SlopeCalculator.exe |
| Auto Drafting | AutoDraft | AutoDraft.exe |
| Project Folder Manager | ProjectFolderManager | ProjectFolderManager.exe; fixed legacy local AppData folder and Project_Folder_Manager.hta header |
| RoadPro | Not an installer key | Per-user Autodesk ApplicationPlugins/RoadPro.bundle/Contents/RoadPro.lsp header |

## Read-only increment

- Scan known uninstall keys under HKCU and HKLM in relevant 32/64-bit views, with read-only product InstallDir fallback when InstallLocation is absent. No shell command, arbitrary registry enumeration or mutation. See Microsoft's [RegistryKey.OpenBaseKey](https://learn.microsoft.com/en-us/dotnet/api/microsoft.win32.registrykey.openbasekey) and [RegistryView](https://learn.microsoft.com/en-us/dotnet/api/microsoft.win32.registryview) documentation.
- Registry path must be a bounded literal drive-qualified path. Reject UNC, non-fixed drives, traversal, environment expansion and existing reparse points. Probe only fixed executable names; read bounded PE header and version resource via [FileVersionInfo](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.fileversioninfo.getversioninfo), never load or launch the file. File detection does not establish signature trust.
- Distinguish not found, scan incomplete/unknown, registered-only, detected, legacy copy, conflicting observations and registered/file version discrepancy. Duplicate registry-view observations are deduplicated. Unknown versions stay unknown.
- Read bounded old Folder Manager and RoadPro headers in audited fixed folders. AutoCAD registry root/subkey evidence is reported separately and does not assert edition, installed executable or compatibility.
- Native home/catalog/tool tabs expose explicit **Scan installed tools** actions. Scans run on worker threads, with read-only results and no network request, path logs or install/update/uninstall.
- Synthetic fixture tests cover old exe names, duplicate views, stale keys, invalid path rejection, conflicting locations, version mismatch, legacy copy, missing evidence and malformed versions.

## Website package contract for the next increment

Read-only audit of current website GitHub source `Asjad-Mehmood/KML-WEBSITE-` (the files below were read by blob SHA; no website changes or actual package downloads):

| Tool | Exact source repository or path | Asset |
|---|---|---|
| Excel to KML | Asjad-Mehmood/kml-convertor | ExcelToKML-Setup.exe |
| Traverse & Level | Asjad-Mehmood/traiverse-realses- | TraverseLevel-Setup.exe |
| Project Folder Manager | Asjad-Mehmood/project-manager-realses- | ProjectFolderManager-Setup.exe |
| Slope Calculator | Asjad-Mehmood/slope-calculator-releases | SlopeCalculator-Setup.exe |
| Auto Drafting | Asjad-Mehmood/autodraft-realases- | AutoDraft-Setup.exe |
| RoadPro | Website exact /roadpro/RoadPro.zip | RoadPro.zip |

Source files: `lib/toolkit/tools.ts` blob `f32192863e58935e1b243f3ef01cb13bedf7f048`; `lib/toolkit/feed.ts` blob `124864726a61324a05dfb0065af7156d18cd61d8`; `lib/products/roadpro.ts` blob `9353a813455e48f5fa06e2da3970f55dc1007bc4`. The feed can omit prelaunch Auto Draft if no version exists; null download/size and an unavailable release are legitimate. Treat owner/repository/file combinations as separate fixed allowlist entries rather than trusting any release under the owner. The website's latest manifest and release asset digest are useful integrity evidence but are not Authenticode or publisher signature verification.

Compatibility discrepancy: current website source says RoadPro requires full AutoCAD/Civil 3D/Map 3D 2013+, while legacy Toolkit's built-in record and bundle manifest say 2014/R19.1+. Do not claim 2013 compatibility or infer edition from a registry root. Real supported editions, series and plugin versions must be validated before install is enabled. The common silent-install switches are only documented for the exact corresponding release; Excel to KML's /NOLAUNCH starts at 4.4.3 and Traverse's at 2.1.1 per source. The existing installer may force-close programs, so real execution must stay unavailable until running-tool detection and ownership gates pass.

## Verification

- [Foundation CI](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50254344440): 152 tests, 0 failed, 0 skipped, zero build errors and warnings; strict cancellation analyzer issue fixed.
- [Windows CI](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50254163662): both deployment builds, native process/window launch, SQLite recovery and offline Tools page construction passed. The verified evidence ZIP digest is `585991e331c174d233ec4d7a2e43dc5013624aa1a31ebea121143eac468b864c`; launch trace contains `CI.ToolInventoryPane:constructed-offline`. Test/doc-only follow-up did not change Windows code. The probe does not scan real runner installations and does not certify actual tool detection on installed products.
- [Internal Windows preview](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50254163662/artifacts/17207955939), seven-day retention. No stable release.

## Release and staging increment

- Uses the existing public `/api/toolkit/feed` via the bounded website transport, no bearer token or automatic startup request. Schema 1, generated time and duplicate fields are checked; known IDs have exact numeric versions and a fixed repository + installer filename or RoadPro website ZIP path. Unknown IDs and remote registry/command fields are not trusted. An omitted tool, missing download, unsafe metadata and available package are distinct states.
- Saves sanitized known release records in a bounded, atomically replaced private cache. Offline/cache results are display-only and cannot stage downloads. Fresh online response is required (received within 1h, generated within 2h); malformed or unavailable response may fall back to the last valid cache. Installed/latest comparison flags ambiguous evidence rather than advising an update.
- Explicit staging action uses a separate no-cookie/no-redirect HTTP handler, exact trusted initial URLs and at most one manually validated redirect to a constrained GitHub release-asset path or canonical RoadPro website origin. Redirect query is never persisted or logged. Reject encoded path tricks and noncanonical source URLs. Actual CDN redirect shapes and real release assets still need representative Windows verification.
- 10-minute deadline, cancellation, streaming SHA-256, bounded disk quota, declared/header/observed length checks and progress updates. Installer cap 512 MiB and RoadPro ZIP cap 32 MiB; successful bytes are published only in the isolated preview staging folder as `package.verified`, with a receipt. Failed/cancelled partial files are cleaned when possible. PE header checks are format checks, not signature checks.
- RoadPro archive inspection allows only RoadPro.lsp, RP_PAVER.pat and README.txt at root or one shared safe folder; rejects duplicate, traversal, extra files, links, reparse points and expansion violations; streams to inert .staged files, never to Autodesk directories.
- Tools and individual tool tabs show current/cached release status, comparison, check/stage/cancel controls. A staging success is hash integrity only; **no authentic publisher trust or authorization to launch**. No approved signer list/signing manifest is available, so all execution and installation remain disabled.
- One consolidated foundation run passed [157 tests, zero errors/warnings](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50255596812), including five focused synthetic package tests. [Windows build](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50255596867) runs independently. No live downloads, install/uninstall or real product scans performed; further extensive interactive acceptance is deferred to a release candidate.

## Remaining implementation and gates

1. Extend explicit manual folder selection and edition/version-aware AutoCAD prerequisites, add installed version verification on representative Windows VMs.
2. Verify actual current release-feed compatibility, exact CDN redirects and representative RoadPro archives against the new policy; add explicit staging cleanup/review UX.
3. Obtain approved publisher identity or signed manifest policy and verify Authenticode/file signatures before enabling execution.
4. Validate RoadPro version and actual AutoCAD edition prerequisites before installation.
5. Add constrained install/remove requests only after trusted artifacts and documented fixed arguments, installer coordination with existing Flutter process, busy-process checks, post-install redetection and typed error reporting. Never force-close AutoCAD or another tool.
6. Pass mocked malicious feed, URL redirect, hash/size, archive, cancellation, busy process, installer exit and version mismatch tests; run actual install/uninstall only in disposable Windows VM. No stable release before verification.
