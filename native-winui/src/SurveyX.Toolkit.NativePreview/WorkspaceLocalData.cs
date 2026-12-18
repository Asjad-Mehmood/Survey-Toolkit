using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class MainWindow
{
    private static string BaseDataDirectory => Path.Combine(PreviewPaths.Root, "Data");
    private readonly LocalBackupRecovery _recovery = new(BaseDataDirectory);
    private LocalToolkitDatabase? _localDatabase;
    private string? _activeStorage;
    private bool _restoreScheduled;
    private LocalRecoveryReview? _recoveryReview;
    private string? _recoverySource;
    private TextBlock? _recoveryText;
    private Button? _pickBackup, _restoreBackup;
    private LocalPreferencesVersion? _localVersion;
    private bool _localBusy = true, _localSyncing;
    private string _localMessage = "Opening isolated storage…";
    private LegacyImportDraft? _importDraft;
    private long _draftRevision;
    private ComboBox? _localTheme;
    private ToggleSwitch? _localCompact;
    private CheckBox? _includeFolder;
    private TextBlock? _localStatus, _importReview;
    private Button? _pickImport, _applyImport, _rollbackImport, _backup;

    private UIElement SettingsPage()
    {
        _localTheme = new ComboBox { Header = "Color theme", ItemsSource = new[] { "System", "Light", "Dark" } };
        _localTheme.SelectionChanged += (_, _) =>
        {
            if (!_localSyncing && _localTheme?.SelectedIndex is >= 0 and <= 2)
                UpdateSettings(_settings with { Theme = (ThemePreference)_localTheme.SelectedIndex });
        };
        _localCompact = new ToggleSwitch { Header = "Compact navigation" };
        _localCompact.Toggled += (_, _) =>
        {
            if (!_localSyncing && _localCompact is not null)
                UpdateSettings(_settings with { CompactNavigation = _localCompact.IsOn });
        };
        _localStatus = Text("");
        AutomationProperties.SetLiveSetting(_localStatus, AutomationLiveSetting.Polite);
        _includeFolder = new CheckBox { Content = "Include saved folder reference (no files copied)" };
        _includeFolder.Checked += (_, _) => ClearImportDraft();
        _includeFolder.Unchecked += (_, _) => ClearImportDraft();
        _importReview = Secondary("");
        AutomationProperties.SetLiveSetting(_importReview, AutomationLiveSetting.Polite);
        _pickImport = Action("Select legacy preferences…", () => _ = ReviewLegacyImportAsync());
        _applyImport = Action("Apply reviewed import", () => _ = ApplyLegacyImportAsync(), true);
        _rollbackImport = Action("Roll back last import", () => _ = RollbackLegacyImportAsync());
        _backup = Action("Create verified backup", () => _ = CreateLocalBackupAsync());
        _recoveryText = Secondary("No backup reviewed.");
        AutomationProperties.SetLiveSetting(_recoveryText, AutomationLiveSetting.Polite);
        _pickBackup = Action("Review backup…", () => _ = ReviewBackupAsync());
        _restoreBackup = Action("Restore reviewed backup on restart", () => _ = ScheduleBackupRestoreAsync(), true);
        RefreshLocalControls();
        return Page(Section(Heading("Settings"), Secondary("Local preferences and recovery for this separate native preview.")),
            Card(Section(Text("Appearance", 18, true), _localTheme, _localCompact)),
            WindowsIntegrationCard(),
            Card(Section(Text("Local storage", 18, true), _localStatus,
                Secondary("Separate SQLite database. Backups contain preferences and job metadata, not account secrets. Keep them private; they are not encrypted."),
                _backup)),
            Card(Section(Text("Backup recovery", 18, true),
                Secondary("Select a Toolkit backup. Recovery rebuilds a separate database from validated preferences and job metadata. The current database, account vault and project files remain untouched. Close and reopen the app to activate."),
                _pickBackup, _recoveryText, _restoreBackup)),
            Card(Section(Text("Move settings from Flutter", 18, true),
                Secondary("Select the original shared_preferences.json. Review supported values before applying. Tokens, cached activity, device identifiers and project files are not imported."),
                _includeFolder, _pickImport, _importReview, _applyImport,
                Secondary("Rollback restores the previous native preferences only if they have not changed since import."),
                _rollbackImport)),
            Card(Section(Text("Privacy and data", 18, true),
                Secondary("Account connection is explicit. Remembered sessions are stored separately using Windows encryption."))));
    }

    private void DetachLocalControls()
    {
        _localTheme = null; _localCompact = null; _includeFolder = null;
        _localStatus = null; _importReview = null; _pickImport = null;
        _applyImport = null; _rollbackImport = null; _backup = null;
        _importDraft = null;
        _recoveryText = null; _pickBackup = null; _restoreBackup = null;
        _recoveryReview = null; _recoverySource = null;
    }

    private void ClearImportDraft()
    {
        if (_localSyncing) return;
        _importDraft = null;
        RefreshLocalControls();
    }

    private void RefreshLocalControls()
    {
        if (_closed) return;
        _localSyncing = true;
        try
        {
            bool idle = !_localBusy && !_restoreScheduled && _sampleCancellation is null;
            bool ready = idle && _localDatabase is not null && _localVersion is not null;
            if (_pickBackup is not null) _pickBackup.IsEnabled = idle;
            if (_restoreBackup is not null) _restoreBackup.IsEnabled = idle && _recoveryReview is not null && _recoverySource is not null;
            if (_recoveryText is not null)
                _recoveryText.Text = _restoreScheduled ? "Restart required before any additional local writes." :
                    _recoveryReview is { } review ?
                        $"Verified backup · {review.Bytes:N0} bytes\nTheme: {review.Theme}; navigation: {(review.CompactNavigation ? "compact" : "wide")}\n" +
                        $"Jobs: {review.JobCount}; unfinished: {review.UnfinishedJobCount} (marked interrupted on reopen)\n" +
                        $"Import rollback receipt: {(review.HasImportReceipt ? "present" : "none")}. Existing data is preserved in its original directory." :
                    "No backup reviewed.";
            if (_localTheme is not null) { _localTheme.SelectedIndex = (int)_settings.Theme; _localTheme.IsEnabled = ready; }
            if (_localCompact is not null) { _localCompact.IsOn = _settings.CompactNavigation; _localCompact.IsEnabled = ready; }
            if (_localStatus is not null) _localStatus.Text = _localMessage;
            if (_includeFolder is not null) _includeFolder.IsEnabled = ready;
            if (_pickImport is not null) _pickImport.IsEnabled = ready;
            if (_applyImport is not null) _applyImport.IsEnabled = ready && _importDraft is { } draft && (draft.Theme.HasValue || draft.CompactNavigation.HasValue || draft.LastWorkspace is not null || draft.UpdateModes.Count > 0 || draft.FolderReference is not null);
            if (_rollbackImport is not null) _rollbackImport.IsEnabled = ready;
            if (_backup is not null) _backup.IsEnabled = ready;
            if (_importReview is not null)
            {
                var d = _importDraft;
                _importReview.Text = d is null ? "No reviewed import." :
                    $"Theme: {d.Theme?.ToString() ?? "unchanged"}\nNavigation: {(d.CompactNavigation is bool compact ? (compact ? "compact" : "wide") : "unchanged")}\n" +
                    $"Last workspace: {d.LastWorkspace ?? "unchanged"}\nTool update preferences: {(d.UpdateModes.Count == 0 ? "unchanged" : string.Join(", ", d.UpdateModes.OrderBy(x => x.Key).Select(x => x.Key + ": " + x.Value)))} (metadata only)\n" +
                    $"Folder reference: {(d.FolderReference ?? "not selected")}\nRejected fields: {d.RejectedFields}; skipped fields: {d.SkippedFields}.";
            }
        }
        finally { _localSyncing = false; }
    }

    private async Task InitializeLocalDataAsync()
    {
        try
        {
            var active = await Task.Run(_recovery.ResolveActiveDirectory);
            if (_closed) return;
            if (active is not LocalResult<string>.Success selected)
            {
                _localMessage = "Storage selection unavailable (" + FailureCode(active) + "). Recover from a verified backup; existing data preserved.";
                return;
            }
            string activeRoot = selected.Value;
            bool recovered = !string.Equals(activeRoot, BaseDataDirectory, StringComparison.OrdinalIgnoreCase);
            var db = new LocalToolkitDatabase(activeRoot);
            var result = await Task.Run(() =>
            {
                if (db.Initialize() is LocalResult<int>.Failure error)
                    return (Preferences: (LocalResult<LocalPreferencesVersion>)new LocalResult<LocalPreferencesVersion>.Failure(error.Code), Interrupted: 0);
                var prefs = db.ReadPreferences();
                // Take only the previous native preview's validated appearance preferences once.
                // The prior JSON remains untouched. Never read legacy Flutter implicitly.
                if (!recovered && prefs is LocalResult<LocalPreferencesVersion>.Success { Value.Revision: 0 } initial &&
                    PreviewUiPreferences.TryLoad(out var old))
                    prefs = db.WritePreferences(initial.Value.Preferences with { Theme = old.Theme, CompactNavigation = old.CompactNavigation }, 0);
                // App owns the single-instance mutex, and the scheduler has not run yet.
                var interrupted = db.MarkInterruptedJobs();
                if (interrupted is LocalResult<int>.Failure failure)
                    return (Preferences: (LocalResult<LocalPreferencesVersion>)new LocalResult<LocalPreferencesVersion>.Failure(failure.Code), Interrupted: 0);
                return (Preferences: prefs, Interrupted: interrupted is LocalResult<int>.Success count ? count.Value : 0);
            });
            if (_closed) return;
            if (result.Preferences is LocalResult<LocalPreferencesVersion>.Success ok)
            {
                _localDatabase = db;
                _activeStorage = activeRoot;
                SetLocalVersion(ok.Value);
                _localMessage = $"SQLite schema {LocalToolkitDatabase.SchemaVersion} · {(recovered ? "recovered storage active" : "local storage ready")}.";
                if (result.Interrupted > 0)
                    _localMessage += $" {result.Interrupted} unfinished job(s) marked interrupted; no automatic rerun.";
            }
            else _localMessage = "Local storage unavailable (" + FailureCode(result.Preferences) + "). Original files preserved.";
        }
        catch (Exception) { _localMessage = "Local storage could not be opened. Original files preserved."; }
        finally
        {
            _localBusy = false;
            RefreshLocalControls();
            UpdateJobControls();
            if (!_closed) _ = RefreshJobHistoryAsync();
        }
    }

    private void SetLocalVersion(LocalPreferencesVersion version)
    {
        _localVersion = version;
        _settings = new ToolkitSettings(version.Preferences.Theme, version.Preferences.CompactNavigation);
        ApplySettings();
    }

    private static string FailureCode<T>(LocalResult<T> result) =>
        result is LocalResult<T>.Failure failure ? failure.Code.ToString() : "Unavailable";

    private async Task SaveLocalSettingsAsync(ToolkitSettings settings)
    {
        if (_closed || _localBusy || _localDatabase is not { } db || _localVersion is not { } prior || settings == _settings) return;
        _importDraft = null;
        await WithLocalOperationAsync(async () =>
        {
            var result = await Task.Run(() => db.WritePreferences(prior.Preferences with
                { Theme = settings.Theme, CompactNavigation = settings.CompactNavigation }, prior.Revision));
            if (_closed) return;
            if (result is LocalResult<LocalPreferencesVersion>.Success ok)
            {
                SetLocalVersion(ok.Value);
                _localMessage = "Appearance preferences saved locally.";
            }
            else _localMessage = "Preferences not changed (" + FailureCode(result) + ").";
        });
    }

    private async Task ReviewLegacyImportAsync()
    {
        if (_localBusy || _localVersion is not { } prior || _localDatabase is null) return;
        bool folder = _includeFolder?.IsChecked == true;
        _importDraft = null;
        await WithLocalOperationAsync(async () =>
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".json");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (_closed || file is null) return;
            var result = await Task.Run(() => LegacyPreferenceReader.ReadFile(file.Path, includeFolder: folder, includeDevice: false));
            if (_closed) return;
            if (result is LocalResult<LegacyImportDraft>.Success ok && _importReview is not null)
            {
                _importDraft = ok.Value;
                _draftRevision = prior.Revision;
                _localMessage = "Read-only review ready. No preferences changed.";
            }
            else _localMessage = "No import reviewed (" + FailureCode(result) + ").";
        });
    }

    private async Task ApplyLegacyImportAsync()
    {
        if (_localBusy || _localDatabase is not { } db || _importDraft is not { } draft || _localVersion is null) return;
        long revision = _draftRevision;
        _importDraft = null;
        await WithLocalOperationAsync(async () =>
        {
            var result = await Task.Run(() =>
            {
                var receipt = db.ApplyImport(draft, revision);
                return (Receipt: receipt, Preferences: receipt is LocalResult<ImportReceipt>.Success ? db.ReadPreferences() : null);
            });
            if (_closed) return;
            if (result.Receipt is LocalResult<ImportReceipt>.Success receipt)
            {
                if (result.Preferences is LocalResult<LocalPreferencesVersion>.Success updated)
                {
                    SetLocalVersion(updated.Value);
                    _localMessage = receipt.Value.Disposition == ImportDisposition.AlreadyApplied ? "This selection was already imported." : "Reviewed preferences imported. Original source unchanged.";
                }
                else DisableLocalWrites("Import committed, but preferences could not be reloaded. Restart to review.");
            }
            else _localMessage = "Import not applied (" + FailureCode(result.Receipt) + "). Review again.";
        });
    }

    private async Task RollbackLegacyImportAsync()
    {
        if (_localBusy || _localDatabase is not { } db || _localVersion is not { } prior) return;
        _importDraft = null;
        await WithLocalOperationAsync(async () =>
        {
            var result = await Task.Run(() => db.RollbackImport(prior.Revision));
            if (_closed) return;
            if (result is LocalResult<LocalPreferencesVersion>.Success ok)
            {
                SetLocalVersion(ok.Value);
                _localMessage = "Import rolled back. Original legacy file unchanged.";
            }
            else _localMessage = "Rollback unavailable (" + FailureCode(result) + "). Newer native edits are not overwritten.";
        });
    }

    private async Task CreateLocalBackupAsync()
    {
        if (_localBusy || _localDatabase is not { } db) return;
        await WithLocalOperationAsync(async () =>
        {
            var result = await Task.Run(db.CreateBackup);
            if (_closed) return;
            _localMessage = result is LocalResult<LocalBackupReceipt>.Success ok
                ? $"Verified backup saved in Data/{Path.GetRelativePath(BaseDataDirectory, Path.Combine(_activeStorage ?? BaseDataDirectory, "Backups"))}: {ok.Value.FileName} ({ok.Value.Bytes:N0} bytes)."
                : "Backup not created (" + FailureCode(result) + "). Existing backups preserved.";
        });
    }

    private async Task ReviewBackupAsync()
    {
        if (_localBusy || _restoreScheduled || _sampleCancellation is not null) return;
        _recoveryReview = null; _recoverySource = null;
        await WithLocalOperationAsync(async () =>
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".sqlite3");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (_closed || file is null) return;
            var result = await Task.Run(() => _recovery.ReviewBackup(file.Path));
            if (_closed) return;
            if (result is LocalResult<LocalRecoveryReview>.Success ok && _recoveryText is not null)
            {
                _recoveryReview = ok.Value;
                _recoverySource = file.Path;
                _localMessage = "Backup verified. Review before scheduling recovery; current data unchanged.";
            }
            else _localMessage = "Backup not reviewed (" + FailureCode(result) + "). Current data unchanged.";
        });
    }

    private async Task ScheduleBackupRestoreAsync()
    {
        if (_localBusy || _restoreScheduled || _sampleCancellation is not null ||
            _recoveryReview is not { } review || _recoverySource is not { } path) return;
        _recoveryReview = null; _recoverySource = null;
        await WithLocalOperationAsync(async () =>
        {
            // No jobs or local writes can start during this operation. If activation is
            // ambiguous after I/O failure, also freeze writes until the next launch.
            var result = await Task.Run(() => _recovery.ScheduleRestore(path, review));
            if (_closed) return;
            _restoreScheduled = true;
            _importDraft = null;
            _localMessage = result is LocalResult<LocalRecoveryReview>.Success
                ? "Verified recovery scheduled. Close and reopen Toolkit. Previous database and backup preserved."
                : "Recovery not confirmed (" + FailureCode(result) + "). Restart before retrying. Existing database and source backup preserved.";
        });
    }

    private async Task WithLocalOperationAsync(Func<Task> work)
    {
        if (_localBusy || _closed || _restoreScheduled || _sampleCancellation is not null) return;
        _localBusy = true;
        RefreshLocalControls();
        UpdateJobControls();
        try { await work(); }
        catch (Exception) { _localMessage = "Local operation could not be completed. Review before retrying."; }
        finally { _localBusy = false; RefreshLocalControls(); UpdateJobControls(); }
    }

    private void DisableLocalWrites(string message)
    {
        _localMessage = message;
        _localVersion = null;
    }
}
