# Phase 06 — Local data, migration and recovery

**Status:** Automated storage, migration, recovery and checkpoint gates passed: 143 foundation tests, zero warnings/errors, both Windows builds, offline Settings/Jobs construction and synthetic recovery into two separate generations with original preservation. Interactive acceptance remains pending. No actual user preferences, project folders or external tool configuration accessed or modified.

## Verified legacy data format

Source audit uses pinned Toolkit commit [fb707bb2e7c95da1d44dcfb4f6c2c50cb67750c8](https://github.com/Asjad-Mehmood/Survey-Toolkit/commit/fb707bb2e7c95da1d44dcfb4f6c2c50cb67750c8), specifically store.dart, settings.dart, update_prefs.dart, workspace_shell.dart, apps.dart, toolkit_model.dart and Runner.rc. Its locked dependencies are shared_preferences 2.5.6, shared_preferences_windows 2.4.1 and path_provider_windows 2.3.0. The Windows plugin [tagged source](https://github.com/flutter/packages/blob/shared_preferences_windows-v2.4.1/packages/shared_preferences/shared_preferences_windows/lib/shared_preferences_windows.dart) reads a JSON dictionary named shared_preferences.json in the application support directory, with the default flutter. key prefix. Toolkit adds toolkit. and stores structured values as JSON-encoded strings.

| Audited key | Import behavior |
|---|---|
| flutter.toolkit.settings | Theme: system/light/dark |
| flutter.toolkit.sidebar-pinned | yes = wide, no = compact (native mapping) |
| flutter.toolkit.workspace-last | home or six known tool IDs, mapped to native route IDs |
| flutter.toolkit.updates | Known tools and valid ask/automatic preferences only; no updater execution |
| flutter.toolkit.folder-manager-folder | Optional, explicitly selected drive-qualified path reference only; no open/move/copy |
| flutter.toolkit.device | Optional validated legacy device ID; disabled by default, not used for telemetry |
| Everything else | Skip, including account/token, cached permissions, feed/activity, project contents, WebView cookies and unknown settings |

The expected installed location is the baseline's roaming AppData company/product directory. The actual installed path must be verified on Windows. The reader accepts a deliberately selected shared_preferences.json, not arbitrary file names or a directory scan. It checks size, outer JSON shape, duplicate keys, bounded/nested JSON and safe path components. Invalid field values are reported as counts; raw credentials and paths are not logged. Legacy source is opened read-only and left untouched.

## Native storage foundation

- Pinned Microsoft.Data.Sqlite 10.0.16 for .NET 10; explicit schema-v1 initialization, application ID, version, bounded database size, quick-check, full SQLite transactions, and typed failure results. Foreign/corrupt databases are not silently overwritten.
- One local preferences repository with optimistic revision checks. Default update policy is not automatic: persisted modes are metadata only; no installer or updater capability is enabled.
- Transactional import with canonical digest of accepted values (not the full source), receipt and pre-import native snapshot. Reapplying the same selection is idempotent. Different import conflicts while a receipt exists. Explicit rollback restores prior preferences only if no newer native edit exists.
- Consistent SQLite provider backups to unique files; validate backup identity/integrity before publishing; fixed 10-copy cap, no silent deletion. Backup contains validated native settings and job metadata, not vault secrets. Backups are not encrypted and must remain in the user's private AppData.
- Durable job metadata state and progress with optimistic revision checks, legal state transitions, 10,000-row cap, explicit interruption marking only after ownership of the single-instance lease. No automatic rerun, job payload or project file data.
- Synthetic unit/integration fixtures for migration, stale writes, duplicate import, rollback, aborting a transaction, backup consistency, corrupt/foreign DB rejection and job recovery. Windows launch probe tests SQLite initialization, write/reopen and backup inside a new disposable fixture directory only.

## Native Settings integration

- Storage initializes on a worker thread after native launch. When the new SQLite preferences are still at revision zero, only previously validated native-preview appearance JSON values are migrated; source JSON is retained. If database validation fails, no new preferences are written and storage controls remain disabled.
- Settings offers a Windows file picker for the legacy JSON, an allowlisted read-only review with actual supported values and skipped/rejected counts, explicit apply, rollback, and a verified backup action. Folder references require explicit selection; legacy device IDs are excluded from this UI. No installation or project file is opened by imported values.
- Appearance writes use the current SQLite revision; failed writes do not apply or persist a changed preference. The preview records interrupted queued/running jobs after acquiring its single-instance lease. Native synthetic calculation now saves queued/running/terminal checkpoints, requires successful terminal persistence before publishing its result, and shows the latest 20 metadata records. Worker-thread progress is persisted when it has advanced by at least five percentage points and at least one second has elapsed since the previous checkpoint; final state always commits separately. Failed intermediate writes prevent successful result publication. Interrupted records are not resumed. The single-instance lease is held until process exit.
- Native Windows CI constructs the Settings UI offline without opening a picker or changing live data. Interactive migration still requires Windows acceptance.

## Offline backup recovery

- The Settings recovery panel is available even when the current SQLite database cannot open. It reviews a user-selected `toolkit-backup-*.sqlite3`, then requires separate confirmation. No credentials or project contents are restored.
- The selected standalone backup is opened read-only, copied to a disposable private staging folder and bounded to 64 MiB. Identity, version, exact known schema, integrity, row types and limits, preferences, import receipt and job-state invariants are validated. A clean SQLite database is rebuilt using known values and parameterized writes, not copied raw schema, triggers, free pages or unknown JSON keys. Review leaves the source and active data untouched. Confirmation revalidates the exact reviewed SHA-256 bytes.
- Restore publishes only a local generation selection. The previous database, its sidecars and the source backup remain in place. A prior selection marker is preserved when changing generation. Activation occurs at next launch: no local jobs/writes start during confirmation or while restart is required; unfinished restored jobs are marked interrupted. Invalid selection fails closed rather than creating a new database. Up to ten recovered generations are retained with no automatic deletion; backup storage is private but not encrypted.
- Automated tests cover repeated generation activation, corrupt original preservation, changed backup rejection, extra schema and invalid state rejection, progress throttling and failed/interrupted checkpoints. Windows launch fixture additionally exercises real SQLite recovery and replacing the selection through the same provider and filesystem.

## Latest verified CI

- [Foundation: 143 passed, zero errors or warnings](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50253544085).
- [Windows: both builds and launch/recovery probe passed](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50253544074). Evidence ZIP SHA-256: `8b9289b7f0601048bbe54a27457214a089cdf1be0c3ff9ca2261c5dca9d9ba74`; `CI.SessionVault:passed`, `CI.LocalStorage:passed`, `CI.AccountPane:constructed-offline`, `CI.LocalSettingsPane:constructed-offline`, `CI.LocalJobsPane:constructed-offline`, `App.MainWindow:activated`, window observed. The expanded storage probe builds two generations and uses Windows file replacement while preserving the original DB.
- [Internal self-contained preview](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50253544074/artifacts/17206882836), seven-day artifact retention. Not a stable release.

## Remaining acceptance

- [Locked-mode validation passed with committed NuGet locks](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50250810676).
- [Windows SQLite runtime, backup and reopen probe passed](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50250473610). The final updated UI and job checkpoint probes also passed.
- [Final foundation CI: 135 tests, 0 failures, 0 warnings/errors](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50251047361).
- [Final Windows CI: both build modes and native launch succeeded](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50251047262).
- Final evidence ZIP SHA-256: `8e0317c69057788ce56c510bcf8dbfeed2a8fbcf4fd572ababc32e3d18124d07`. Trace: `CI.SessionVault:passed`, `CI.LocalStorage:passed`, `CI.AccountPane:constructed-offline`, `CI.LocalSettingsPane:constructed-offline`, `CI.LocalJobsPane:constructed-offline`, `App.MainWindow:activated`; window observed. This is an automated launch probe, not interactive acceptance or a speed benchmark.
- Validate interactive calculation cancellation, actual shutdown/restart, history, and checkpoint performance for long-running real jobs.
- Complete interactive restoration/migration/rollback/backup UI validation on a representative Windows installation. Generation selection is not a power-loss certification.
- Test actual Windows legacy file selection with representative sanitized fixtures, interruption and restart, missing/corrupt preferences, native AppData isolation and rollback. No old tokens or WebView profile copied. Account restoration always uses the explicit Phase 05 vault and online checks.
