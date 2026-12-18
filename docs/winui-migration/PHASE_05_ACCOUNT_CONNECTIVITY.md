# Phase 05 — Website connectivity and account gateway

**Status:** Implementation in progress; explicit live account controls now wired in the native preview. No production deployment, live credential tests or automatic website connection.

## Transport and existing API compatibility

- Explicit opt-in adapter for the known SurveyX website operations, using the closed route map and request schema from Phase 03. No arbitrary URL input, automatic redirects, cookies, credential logging, or telemetry.
- HTTPS and platform certificate validation, bounded connection pool, a 25-second total request/body/retry deadline, 1 MiB response limit, and typed cancellation/network/error outcomes.
- Limited retry with backoff, jitter and bounded Retry-After only for read-only account, permission and feed GET requests. No automatic retries of login, register, verification, password reset, device poll, handoff or other POST operations.
- Typed gateway for existing login/register, email confirmation and resend, password reset request, browser device sign-in start/poll, account restore, toolkit permission, logout, web handoff, standalone app code and feed responses.
- Synthetic responses and injected HTTP handlers for tests; no request to the live website, no production credential or user data. The catalog preview composition remains offline. Account transport is separate and constructed only when the user explicitly enables account actions; CI cannot enable it.

## Session coordination

- Session controller separates identity, verification, signed-out, offline and unverified state. A positive tester permission is valid only within a five-minute monotonic window; refresh removes prior proof immediately. Network and authorization failures never unlock restricted features.
- Single-flight account actions, explicit verification retry/resend, local-first sign-out, and epoch checks discard late login/permission responses. A remote sign-out failure is reported rather than claiming revocation. No token in UI state.
- Synthetic race, offline, expiry, refresh and verification tests passed in run 50246756110 (102/102 total, zero warnings/errors). Browser device state now enforces a three-second minimum between request starts, a five-minute local challenge lifetime, server denial/expiry, local cancellation and a separate permission check; four browser-device tests passed; 106/106 foundation tests with zero warnings/errors in run 50247328864. Manual browser launch and explicit poll controls are integrated; no background polling.
- Single-flight, permission-gated account capabilities expose only scoped standalone app codes and validated handoff links; stale results and revoked permissions are rejected. Explicit password reset requests do not change local account state. Four capability tests passed in [run 50247695574](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50247695574): 110/110 total, zero warnings/errors.

## Windows credential vault

- Current-user DPAPI via the pinned .NET ProtectedData package; encrypted atomic replacement within the distinct preview account folder, bounded read, no plaintext fallback, no stored profile or permission, validated bearer characters, typed failure and explicit clear.
- Synthetic Windows probe passed in run 50247328894: round trip, no plaintext in ciphertext, corruption rejection, and clearing only a unique fixture directory. No live credentials or actual account state are read or written by the probe.
- Adapter is connected through a typed token-only vault interface. Explicit Remember, Restore and Forget operations; new sign-in clears earlier saved token; live re-verification on restore; logout clears disk before remote revocation; an unreadable or uncleared vault requires explicit removal. Same-process stale response/restore protections and token rotation tests added. If file removal fails, the UI warns the old credential may remain; restoration is never automatic even after restart. Old Flutter tokens are never migrated. DPAPI is not protection against code executing as the same Windows user.

## Remaining acceptance

- Transport/gateway foundation suite passed: 92/92, no failures, in [run 50246338925](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50246338925). Session/device tests passed (106/106); Windows automated launch and synthetic vault probe passed. Account capability regression also passed (110/110).
- Protected-store lifecycle mock tests passed, 121/121 foundation tests in [run 50249592654](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50249592654). Both Windows builds and stable launch passed in [run 50249592513](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50249592513); checksum-verified trace confirms CI.SessionVault:passed and CI.AccountPane:constructed-offline. Interactive and staging checks remain.
- Native Account route implements email/password, signup, email verification/resend, reset request, browser device flow, refresh access, save/restore/forget and sign-out. CI constructs the disabled account pane before opening Home; real staging validation remains required. Ensure no automatic credential transfer to independent apps; explicit, constrained app-code and handoff flows.
- Browser cadence, expiry and local cancellation passed mock tests; test real integration only using dedicated staging accounts. No automatic account creation or email send in CI.
- Verify interactive Windows flows, offline startup, revoked/expired sessions, safe logout, and recovery. Do not treat network availability or a cached profile as permission.
