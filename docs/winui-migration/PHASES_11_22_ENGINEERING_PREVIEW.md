# Consolidated native engineering preview — phases 11–22

**Channel:** isolated `winui-next`, version 0.11.0-preview. This is an implementation milestone, not final completion of the original 22-phase roadmap or a certified production engineering product. No change to the Flutter release, existing installation paths, public download feed, production website, customer files, or signing policy.

## Delivered vertical slice

| Phase | Implemented in this batch | Still gated / deliberately limited |
|---|---|---|
| 11 Projects | Versioned immutable project snapshot, stable identity and revision, local file pickers, read-only source, explicit save, source SHA-256, edit/undo and unsaved-change confirmation | Historical Folder Manager template/config parity, full project asset hierarchy, automatic recovery, conflict workflow and multi-project index |
| 12 Core & QA | Bounded finite coordinate/height inputs, grid segment, bearings, slope, translated compensated polygon area, self-crossing rejection, reference tests, input/CRS revisions in QA | Full topology, robust exact predicates, dimensional result metadata and independent domain review |
| 13 CRS | Explicit longitude/latitude order, ordinary WGS84 UTM north/south zones, bounded forward/inverse conversion, no local-grid pseudo-conversion | Authoritative PROJ/EPSG catalog, alternate datums/grids, geodesics, exceptional zones, full numerical acceptance |
| 14 Exchange | Bounded CSV and XLSX point input; worksheet name, exact header, cached formula values only, safe XML/ZIP parsing, project JSON, CSV/KML/KMZ/GeoJSON/DXF and text QA package | Arbitrary column mapper, Excel export, rich KML paths/styles, PDF, full independent format compatibility |
| 15 Survey | Distance/bearing/grade/angle, polygon area, observation-based Bowditch, BS/FS level reduction and optional known closure | General observation edit, transit, resection and weighted least squares/covariance, validated tolerance standards |
| 16 Graphics | Paged/filterable point list, selectable sampled 2D plan plot, edit/add/undo, pan/zoom/fit; source and export retain all points | High-density virtualized spatial index/GPU renderer, multi-layer editor, snapping, durable autosave, DPI/accessibility/100k–1M benchmarks |
| 17 CAD | Minimal R12 ASCII DXF POINT and optional consecutive LINE layers, metric coordinate metadata in package QA | Golden drawing/template/annotation parity, arbitrary DWG/DXF handling, independent CAD viewer and signed AutoCAD adapter |
| 18 Roads | Straight tangent station/right offset; single signed circular arc from a bearing; parabolic vertical curve/grade/turning station | Production alignment sequences, spirals, stations, corridor, profiles/cross-sections, superelevation and engineering design standards |
| 19 Terrain | Three-point elevation interpolation without extrapolation; cut/fill for one linear triangle against a constant design elevation | TIN/breaklines/contours, surfaces/holes, surface-to-surface and field validation |
| 20 Workflow | Explicit one-click compatible deliverable bundle, staged directory rename, input/result QA, cancellation, local-only data, product documentation link | Multi-file queued pipelines, PDF, optional consent-controlled AI and collaboration |
| 21 Release validation | Core tests, Windows compile/launch, package hash/size recheck, dependency inventory and internal evidence; capture screenshots | Independent full numerical/legacy parity, clean install/upgrade/rollback, accessibility, performance and security/license review |
| 22 Rollout | Separate internal preview build and migration checklist with public release held | Actual signing credentials, signed updater and feed, real opt-in testers, owner-approved stable cutover and rollback drill |

## Using the workspace

Open **Engineering** from the dashboard/sidebar. Begin with the four-point synthetic sample, open an `.sxproject` snapshot or import a CSV/XLSX dataset. Specify project name, horizontal CRS and vertical reference before importing. CRS codes: 0 = local metre grid with no earth reference; 4326 = WGS84 longitude/latitude; 32601–32660 / 32701–32760 = WGS84 UTM with explicit hemisphere. Point identifiers are 1–64 letters/digits plus underscore/hyphen/dot with an alphanumeric first character; duplicate identifiers are rejected.

CSV/Excel use `ID,X,Y[,Z]` or matching coordinate headers (`ID,Easting,Northing[,Elevation]` or `ID,Longitude,Latitude[,Elevation]`). UTF text CSV uses decimal point and comma separator, no multiline fields. Excel uses a point worksheet with columns A–D and cached numeric/string cells; enter the exact worksheet name if the file has multiple sheets. Formula evaluation, macros, remote spreadsheet links, arbitrary file extractions and unknown CRSs are not supported. Limits: 100,000 points, 32 MiB source file, 96 MiB expanded workbook.

Use **Points & plan** to filter by ID, page through rows, edit/add and undo the last in-memory change; the plot samples at most approximately 1,000 positions (plus a selected point). Plot north is up; geographic plotting is angular, not a metric map. Use **Calculations** for the documented method-specific inputs. Bowditch/level inputs use explicit observed quantities, not an inferred traverse. Earthworks are only a single triangle with no allowance for shrink/swell. Distances are grid distances, not ground distances. Unknown Z is represented as an empty field in CSV and 0 in DXF; geographic exports deliberately omit height because a vertical datum transformation is not implemented.

Export creates a uniquely named directory under the user's explicit folder selection, writes a project snapshot, QA and selected compatible outputs, then renames the staging directory into place. Existing files are not replaced; cancel/failure removes only this attempt's created files where safe. This is a local same-filesystem staging strategy, not crash-proof multi-file transaction guarantee. Preserve the raw source separately. QA records project/source hash/revision and latest calculation inputs/preview result; all outputs remain on the user's PC.

## Technical boundaries

- Platform-neutral deterministic files: `SurveyProject.cs`, `SurveyCalculations.cs`, `SurveyExchange.cs` in SurveyX.Engine.Core. No new package dependency or Windows reference in the engine. Unit/control tests in `EngineeringWorkbenchTests.cs`.
- WinUI pane in `EngineeringPane.cs`; known route, separate UI state; no arbitrary URLs/executables, uploads, account actions or file access from construction. Calculation and I/O jobs run on a worker; an active operation blocks closing and can be cancelled. The offline launch probe constructs the pane only.
- The series-based UTM implementation is deliberately restricted to the selected ordinary zone and hemisphere. Reference definitions: [PROJ UTM](https://proj.org/en/stable/operations/projections/utm.html), [EPSG 32643](https://epsg.io/32643). Numeric tests include false easting/northing, central-meridian control and round-trip; these are not independent comprehensive survey certification.
- `Collect-PreviewReleaseEvidence.ps1` checks digests, the observed preview window and dependency locks, then emits a release evidence JSON with release eligibility **false**. Dependency inventory is not a complete license/vulnerability SBOM. No signer or deployment secret is consumed.

## Final beta/stable gates

1. Complete actual legacy embedded workflow parity and account handoff with trusted signing, full CAD compatibility, clean installer upgrade/uninstall/rollback, and recovery on representative test PCs. Do not retire the working Flutter distribution before acceptance.
2. Independent control data and professional review of all engineering methods, unsupported datum refusal, source preservation, export imports into independent GIS/CAD applications, and end-to-end test of the native engineering UI.
3. Complete accessibility, 100/125/150/200% scaling, native dark/high contrast, keyboard/screen reader, and measured startup/memory/throughput against the old app; no performance claim based on CI launch time.
4. Review dependencies/licenses/vulnerabilities, use approved signing and signed manifest/updater, test stop/rollback criteria, create isolated signed beta feed, obtain opt-in testers.
5. Only after owner approves stable migration and the above acceptance results have passed: update download/feed, publish signed release, monitor and preserve rollback. Do not disable Windows security or replace stable builds with unsigned artifacts.
