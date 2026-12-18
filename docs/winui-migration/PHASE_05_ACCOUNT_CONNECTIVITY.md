# Phase 05 — Website connectivity and account gateway

**Status:** Implementation in progress; not enabled in the native preview or production.

## Transport and existing API compatibility

- Explicit opt-in adapter for the known SurveyX website operations, using the closed route map and request schema from Phase 03. No arbitrary URL input, automatic redirects, cookies, credential logging, or telemetry.
- HTTPS and platform certificate validation, bounded connection pool, a 25-second total request/body/retry deadline, 1 MiB response limit, and typed cancellation/network/error outcomes.
- Limited retry with backoff, jitter and bounded Retry-After only for read-only account, permission and feed GET requests. No automatic retries of login, register, verification, password reset, device poll, handoff or other POST operations.
- Typed gateway for existing login/register, email confirmation and resend, password reset request, browser device sign-in start/poll, account restore, toolkit permission, logout, web handoff, standalone app code and feed responses.
- Synthetic responses and injected HTTP handlers for tests; no request to the live website, no production credential or user data. The preview composition continues to use offline services.

## Remaining acceptance

- Run the foundation and native Windows build regression suites; fix any compilation/test failures.
- Implement session coordination with strict offline authorization semantics, cancellation, single-flight and stale-result protection. Add Windows user-scoped protected credential storage with clear migration/logout rules.
- Wire sign-in and account status into the shell only after dedicated testing. Ensure no automatic credential transfer to independent apps; explicit, constrained app-code and handoff flows.
- Validate browser device polling cadence, expiry and cancellation; test real integration only using dedicated staging accounts. No automatic account creation or email send in CI.
- Verify interactive Windows flows, offline startup, revoked/expired sessions, safe logout, and recovery. Do not treat network availability or a cached profile as permission.
