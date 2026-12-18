# Phase 07 — Tool detection and package manager

**Status:** Initial read-only inventory rules, native Windows adapter, explicit scan controls and synthetic tests implemented; CI pending. Package execution remains disabled.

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

## Remaining implementation and gates

1. Extend explicit manual folder selection and edition/version-aware AutoCAD prerequisites, add installed version verification on representative Windows VMs.
2. Build validated feed cache with freshness and installed/latest discrepancy states. No dynamic executable names or arbitrary commands.
3. Implement bounded download state machine, HTTPS origin/path allowlists including manually validated redirects, streaming hash/size, cancellation and staging; signed-manifest/Authenticode verification policy.
4. Implement bounded archive extraction with path, link, duplicate, compression and total expansion checks; verify known RoadPro package contents.
5. Add constrained install/remove requests only after trusted artifacts and documented fixed arguments, installer coordination with existing Flutter process, busy-process checks, post-install redetection and typed error reporting. Never force-close AutoCAD or another tool.
6. Pass mocked malicious feed, URL redirect, hash/size, archive, cancellation, busy process, installer exit and version mismatch tests; run actual install/uninstall only in disposable Windows VM. No stable release before verification.
