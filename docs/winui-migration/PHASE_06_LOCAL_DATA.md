# Phase 06 — Local data, migration and recovery

**Status:** Storage engine and read-only migration parser implemented; 134 foundation tests passed with zero warnings and errors; generated dependency locks committed and locked-mode build passed. Windows SQLite write/backup/reopen probe passed. New Jobs history and native settings controls await final CI. No actual user preferences, project folders or external tool configuration accessed or modified.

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
- Appearance writes use the current SQLite revision; failed writes do not apply or persist a changed preference. The preview records interrupted queued/running jobs after acquiring its single-instance lease. Native synthetic calculation now saves queued/running/terminal checkpoints, requires successful terminal persistence before publishing its result, and shows the latest 20 metadata records. Intermediate progress is currently display-only; interrupted records are not resumed. The single-instance lease is held until process exit. Safe offline restoration remains pending.
- Native Windows CI constructs the Settings UI offline without opening a picker or changing live data. Interactive migration still requires Windows acceptance.

## Remaining acceptance

- [Locked-mode validation passed with committed NuGet locks](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50250810676).
- [Windows SQLite runtime, backup and reopen probe passed](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50250473610). Final updated UI and job checkpoint probes pending.
- [Foundation CI evidence: 134 tests passed](https://github.com/Asjad-Mehmood/Survey-Toolkit/actions/runs/50250473477).
- Validate interactive calculation cancellation, actual shutdown/restart and history. Add throttled intermediate checkpoints for long-running real jobs before enabling them.
- Add an offline validated backup restoration wizard, preserving both the failed database and independent project folders; complete interactive migration/rollback/backup UI validation.
- Test actual Windows legacy file selection with representative sanitized fixtures, interruption and restart, missing/corrupt preferences, native AppData isolation and rollback. No old tokens or WebView profile copied. Account restoration always uses the explicit Phase 05 vault and online checks.
