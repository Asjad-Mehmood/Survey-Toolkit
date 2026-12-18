# Phase 05 — Website connectivity and account gateway

**Status:** Implementation in progress; not enabled in the native preview or production.

## Transport and existing API compatibility

- Explicit opt-in adapter for the known SurveyX website operations, using the closed route map and request schema from Phase 03. No arbitrary URL input, automatic redirects, cookies, credential logging, or telemetry.
- HTTPS and platform certificate validation, bounded connection pool, a 25-second total request/body/retry deadline, 1 MiB response limit, and typed cancellation/network/error outcomes.
- Limited retry with backoff, jitter and bounded Retry-After only for read-only account, permission and feed GET requests. No automatic retries of login, register, verification, password reset, device poll, handoff or other POST operations.
- Typed gateway for existing login/register, email confirmation and resend, password reset request, browser device sign-in start/poll, account restore, toolkit permission, logout, web handoff, standalone app code and feed responses.
- Synthetic responses and injected HTTP handlers for tests; no request to the live website, no production credential or user data. The preview composition continues to use offline services.

## Session coordination

- Memory-only controller separates identity, verification, signed-out, offline and unverified state. A positive tester permission is valid only within a five-minute monotonic window; refresh removes prior proof immediately. Network and authorization failures never unlock restricted features.
- Single-flight account actions, explicit verification retry/resend, local-first sign-out, and epoch checks discard late login/permission responses. A remote sign-out failure is reported rather than claiming revocation. No token in UI state.
- New synthetic race, offline, expiry, refresh and verification tests. No persistence, UI registration, device-poll scheduling or production credential migration yet.

## Remaining acceptance

- Transport/gateway foundation suite passed: 92/92, no failures, in [run 50246338925](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50246338925). Re-run with the new session tests and validate Windows runtime.
- Validate session coordination and cancellation tests. Add Windows user-scoped protected credential storage with clear migration/logout rules.
- Wire sign-in and account status into the shell only after dedicated testing. Ensure no automatic credential transfer to independent apps; explicit, constrained app-code and handoff flows.
- Validate browser device polling cadence, expiry and cancellation; test real integration only using dedicated staging accounts. No automatic account creation or email send in CI.
- Verify interactive Windows flows, offline startup, revoked/expired sessions, safe logout, and recovery. Do not treat network availability or a cached profile as permission.
