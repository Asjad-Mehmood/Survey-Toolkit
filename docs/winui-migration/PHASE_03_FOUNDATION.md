# Phase 03 — Modular architecture bootstrap

**Status:** Foundation implementation extended on winui-next; platform-neutral build and 68 tests passed. Package locks reviewed, committed and verified by locked-mode CI. This isolated foundation can be compiled/tested independently while Windows compatibility validation is open. No native shell integration, release or Flutter modification.

## Deliverables

- Initial five platform-neutral .NET 10 library projects plus xUnit executable tests (increment added Composition, making seven projects); solution uses .slnx. Dependencies are directed inward: Presentation -> Application -> Contracts/Engine; Infrastructure -> Contracts; no WinUI, OS adapters, networking or package dependencies in engine code.
- Immutable six-module catalog matching legacy IDs, explicit capability/prerequisites, internal routes, versioned settings schema. Offline/unknown readiness is explicit and does not grant account access.
- Constructor-injected asynchronous catalog use case, TimeProvider, cancellation and INotifyPropertyChanged view model with safe errors and no partial result on cancellation. Memory adapters and closed structured diagnostic codes.
- Typed metre/international-foot and radian/degree conventions; projected point with explicit EPSG code; typed distance result, immutable warnings and error code. Reject mixed CRS, non-finite input, numeric overflow; scaled hypot avoids premature overflow. EPSG is not independently validated; cannot claim geodesic or certified accuracy.
- Opaque user-selected read-stream interface. No file path authority, installer launch, account tokens or external logging or automatic upload.
- Initial regression tests including Phase 01 synthetic grid spacing; independently simple 3-4-5 check, overflow and cancellation, architecture test, mock catalog, no exception detail in UI/event output and memory settings isolation.
- Branch-filtered Linux test workflow, no Windows runner or release credentials needed for these libraries; exact xUnit v3 test dependency. All seven dependency lockfiles reviewed and committed after successful CI.

## Verified CI result (18 December 2026)

[Native C# foundation run 50232550567](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50232550567), source commit 05577a7cc64d02bfdc200aefe681c548539c3c57:
- Release restore and build of the six-project solution on Linux: success, 0 warnings, 0 errors.
- xUnit: 15 total, 0 failed, 0 errors, 0 skipped, 0 not run.
- These tests validate the isolated foundation only. They do not establish real Windows runtime behavior, comprehensive legacy parity or engineering accuracy.

## Service and compatibility increment

This increment is based on the Phase 01 pinned Flutter commit fb707bb2e7c95da1d44dcfb4f6c2c50cb67750c8, specifically account/api.dart, account/account.dart, cli.dart, toolkit/feed.dart, toolkit/detect.dart, toolkit/toolkit_model.dart and site_hosts.dart.

- Dependency injection: explicit preview-only composition project registers validated services, in-memory state, mock readiness/account, clock, redacted diagnostics and a bounded scheduler. CommunityToolkit.Mvvm provides ObservableObject and a cancellable AsyncRelayCommand. No HTTP client or production account registration in this composition.
- Job runner: two concurrent workers, eight outstanding admission slots by default. CPU work dispatched off calling thread, queued and active cooperative cancellation, typed completion/failure/backpressure and constrained stage/percentage progress. No persistent jobs or installer execution.
- HTTP wire contract: closed operation mapping for 14 legacy routes; app/version/platform headers and JSON body validation; actual request exercised by a synthetic HttpMessageHandler. Device telemetry is explicitly disabled. Responses classify auth/permission/service failure, email challenge, account identity, browser poll, handoff, app code and feed schema. Enforce HTTPS origin/port, approved workspace and sign-in tool IDs; reject duplicate JSON keys, malformed or oversized payloads. Feed is display-only and cannot authorize downloads. Sensitive response models do not print their fields by default. No live HTTP requests, retries, credential store or production changes.
- CLI wire contract: parse detect/install/uninstall/auto-update/startup/app-code and format legacy package/startup/app-code exit codes/JSON. Conflicting commands and unknown tool IDs are rejected intentionally; no dispatch, file writes, registry or process operations. These are contract fixtures, not a new CLI executable.
- Synthetic JSON fixtures are source-derived, not private user data. Added adversarial and integration tests for requests/responses, queue admission and cancellation, and DI. Dependency locks are uploaded by the branch-only CI for review.
- Limitations: full install/download detection and auto-update response fixtures, staging HTTP compatibility, real Windows adapters and clean-VM launch are future gates. Do not infer complete legacy parity.

## Verified extended CI result (18 December 2026)

[Native foundation run 50233383563](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50233383563), commit cc4511e2de538fcca76d90ecc5e2194cb295e03d:
- Release build: 0 warnings, 0 errors.
- Tests: 68 total; 0 failures, 0 errors, 0 skipped/not run.
- [Dependency-lock artifact](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50233383563/artifacts/17197538759) was downloaded and SHA-256 verified (23ba9609ee36cf01433f39ac417d0142a8869e8d2bc615a421a45fc109f493ab). All seven paths, project/package references, package versions and hash formats reviewed. Lockfile contents committed unmodified. This is dependency review, not a complete third-party vulnerability audit.
- Direct runtime dependencies: CommunityToolkit.Mvvm 8.4.0, Microsoft.Extensions.DependencyInjection 10.0.0; xUnit 3.2.2 is isolated to tests. CI now uses locked restore and opts out of CLI/test telemetry. Locked-mode restore, build and all 68 tests repeated successfully in [run 50233564644](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50233564644), commit cb0274f3dcc9f06a10ba5317a713d800447cfc13, with zero warnings/errors.

## Remaining work

- [x] Verify build/tests on CI.
- [x] Review and commit all seven native-foundation dependency lockfiles.
- [x] Verify locked-mode foundation CI and review Phase 02 Windows app locks (see Phase 02).
- [x] Initial legacy CLI and HTTP contract fixtures based on pinned Flutter sources; mock request/response validation and versioning.
- [ ] Full detect/auto-update response parity, detailed signed package validation and actual HTTP transport in Phases 05–08.
- [x] Bootstrap typed protocol/job errors, bounded scheduling/progress, DI composition and CommunityToolkit.Mvvm command adapter.
- [ ] Add workload/memory benchmarking and durable job state in later phases.
- [ ] Integrate with the native shell only after Phase 02 compatibility gate; launch with mock readiness/services and verify responsiveness, cancellation and navigation.
- [ ] Durable configuration and safe local structured log storage/rotation later; no preview access to real user data.
- [ ] Complete full architecture boundary and fixture parity test matrix before marking Phase 03 complete.

See [source and test commands](../../native-core/README.md), [master plan](MASTER_PLAN.md), [Phase 02](PHASE_02_COMPATIBILITY.md).
