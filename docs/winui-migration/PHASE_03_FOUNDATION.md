# Phase 03 — Modular architecture bootstrap

**Status:** Initial implementation on winui-next; platform-neutral CI build and tests passed. This isolated foundation can be compiled/tested independently while Windows compatibility validation is open. No native shell integration, release or Flutter modification.

## Deliverables

- Five platform-neutral .NET 10 library projects plus xUnit executable tests; solution uses .slnx. Dependencies are directed inward: Presentation -> Application -> Contracts/Engine; Infrastructure -> Contracts; no WinUI, OS adapters, networking or package dependencies in engine code.
- Immutable six-module catalog matching legacy IDs, explicit capability/prerequisites, internal routes, versioned settings schema. Offline/unknown readiness is explicit and does not grant account access.
- Constructor-injected asynchronous catalog use case, TimeProvider, cancellation and INotifyPropertyChanged view model with safe errors and no partial result on cancellation. Memory adapters and closed structured diagnostic codes.
- Typed metre/international-foot and radian/degree conventions; projected point with explicit EPSG code; typed distance result, immutable warnings and error code. Reject mixed CRS, non-finite input, numeric overflow; scaled hypot avoids premature overflow. EPSG is not independently validated; cannot claim geodesic or certified accuracy.
- Opaque user-selected read-stream interface. No file path authority, installer launch, account tokens or external logging or automatic upload.
- Initial regression tests including Phase 01 synthetic grid spacing; independently simple 3-4-5 check, overflow and cancellation, architecture test, mock catalog, no exception detail in UI/event output and memory settings isolation.
- Branch-filtered Linux test workflow, no Windows runner or release credentials needed for these libraries; exact xUnit v3 test dependency. First restore creates lockfiles; review and commit locks after successful CI.

## Verified CI result (18 December 2026)

[Native C# foundation run 50232550567](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50232550567), source commit 05577a7cc64d02bfdc200aefe681c548539c3c57:
- Release restore and build of the six-project solution on Linux: success, 0 warnings, 0 errors.
- xUnit: 15 total, 0 failed, 0 errors, 0 skipped, 0 not run.
- These tests validate the isolated foundation only. They do not establish real Windows runtime behavior, comprehensive legacy parity or engineering accuracy.

## Remaining work

- [x] Verify build/tests on CI.
- [ ] Review and commit transitive dependency lockfiles.
- [ ] Port actual legacy CLI and HTTP contract fixtures based on pinned Flutter sources (Phase 01 inventory); mock HTTP response validation and versioning, richer service contracts.
- [ ] Complete error model, job scheduling/progress, actual DI composition and CommunityToolkit.Mvvm command adapter; add bounded working-set tests.
- [ ] Integrate with the native shell only after Phase 02 compatibility gate; launch with mock readiness/services and verify responsiveness, cancellation and navigation.
- [ ] Durable configuration and safe local structured log storage/rotation later; no preview access to real user data.
- [ ] Complete full architecture boundary and fixture parity test matrix before marking Phase 03 complete.

See [source and test commands](../../native-core/README.md), [master plan](MASTER_PLAN.md), [Phase 02](PHASE_02_COMPATIBILITY.md).
