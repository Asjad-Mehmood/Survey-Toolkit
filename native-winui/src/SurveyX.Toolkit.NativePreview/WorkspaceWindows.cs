using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using WinRT.Interop;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class MainWindow
{
    private PreviewUpdatePreferences _updatePreferences = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly PreviewTray _updateTray = new(2);
    private TextBlock? _updateSummary, _startupSummary;
    private Button? _updateMode, _notificationMode, _startupMode;
    private string? _windowsMessage;
    private PreviewStartup.State _startupState = PreviewStartup.State.Unavailable;
    private bool _scheduleStorageHealthy = true;

    private void InitializeWindowsIntegration()
    {
        if (PreviewBootDiagnostics.Enabled) return;
        _updatePreferences = PreviewUpdateStore.Load();
        _updateTimer.Tick += UpdateTimer_Tick;
        ApplyUpdateTimer();
    }

    private void ApplyUpdateTimer()
    {
        if (!_closed && _scheduleStorageHealthy && _updatePreferences.AutomaticChecks && !PreviewBootDiagnostics.Enabled)
            _updateTimer.Start();
        else _updateTimer.Stop();
    }

    private void UpdateTimer_Tick(object? sender, object e)
    {
        if (_closed || !_scheduleStorageHealthy || !_updatePreferences.AutomaticChecks ||
            _releaseBusy || _packageCancellation is not null || _inventoryScanning) return;
        if (_updatePreferences.NextCheck is { } due && due > DateTimeOffset.UtcNow) return;
        _ = RefreshReleasesAsync(cached: false);
    }

    private UIElement WindowsIntegrationCard()
    {
        _startupState = PreviewBootDiagnostics.Enabled ? PreviewStartup.State.Unavailable : PreviewStartup.Read();
        _updateSummary = Secondary("");
        _startupSummary = Secondary("");
        _updateMode = Action("", () => ChangeUpdatePreferences(_updatePreferences with
        {
            AutomaticChecks = !(_updatePreferences.AutomaticChecks && _scheduleStorageHealthy),
            NextCheck = !(_updatePreferences.AutomaticChecks && _scheduleStorageHealthy) ? DateTimeOffset.UtcNow.AddMinutes(1) : _updatePreferences.NextCheck
        }));
        _notificationMode = Action("", () => ChangeUpdatePreferences(_updatePreferences with { Notifications = !_updatePreferences.Notifications }));
        _startupMode = Action("", ChangeStartup);
        RefreshWindowsControls();
        return Card(Section(
            Text("Windows integration & updates", 18, true),
            Secondary($"{PreviewBuild.Channel} · {PreviewBuild.Version}"),
            _startupSummary, _startupMode,
            _updateSummary, _updateMode, _notificationMode,
            ReleaseCheckButton(), PackageStatusLabel(),
            Secondary("Automatic checks only read the six companion release records while this app is open. No automatic downloads, installs, service or background process after exit."),
            Secondary("Self-update locked: signed native-preview releases and a rollback-capable updater are required. The stable Toolkit is not modified.")));
    }

    private void ChangeStartup()
    {
        if (_closed || PreviewBootDiagnostics.Enabled) return;
        var enabled = _startupState != PreviewStartup.State.Enabled;
        bool changed = PreviewStartup.Set(enabled);
        _startupState = PreviewStartup.Read();
        _windowsMessage = changed ? (enabled ? "Preview added to Windows sign-in startup." : "Preview startup entry removed.") : "Startup entry was not changed.";
        RefreshWindowsControls();
    }

    private void ChangeUpdatePreferences(PreviewUpdatePreferences proposed)
    {
        if (_closed || PreviewBootDiagnostics.Enabled) return;
        if (PreviewUpdateStore.Save(proposed))
        {
            _updatePreferences = proposed;
            _scheduleStorageHealthy = true;
            _windowsMessage = "Update preferences saved.";
            if (!proposed.Notifications) _updateTray.Remove();
        }
        else
        {
            // Stop background requests if durable configuration cannot be confirmed.
            _scheduleStorageHealthy = false;
            _windowsMessage = "Update preferences could not be saved. Automatic checks paused for this session.";
        }
        ApplyUpdateTimer();
        RefreshWindowsControls();
    }

    private void RecordReleaseCheck(bool fresh)
    {
        if (_closed || PreviewBootDiagnostics.Enabled) return;
        var state = _updatePreferences.RecordAttempt(DateTimeOffset.UtcNow, fresh);
        if (fresh && state.Notifications && !_inventoryScanning && _inventoryError is null && _inventory.Count > 0 && _releaseSnapshot is { } snapshot)
        {
            var updates = snapshot.Catalog.Tools.Where(t => t.Availability == ReleaseAvailability.Available &&
                PackageReleasePolicy.Compare(_inventory.GetValueOrDefault(t.ToolId), t) == ReleaseComparison.UpdateAvailable)
                .OrderBy(t => t.ToolId, StringComparer.Ordinal).Select(t => $"{t.ToolId}:{t.Version}").ToArray();
            if (updates.Length > 0)
            {
                string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", updates))));
                if (state.LastNotification != key && _updateTray.Show(WindowNative.GetWindowHandle(this),
                    $"{updates.Length} detected tool(s) have a newer release listed. Review in SurveyX Toolkit."))
                    state = state with { LastNotification = key };
            }
        }
        _updatePreferences = state;
        if (!PreviewUpdateStore.Save(state))
        {
            _scheduleStorageHealthy = false;
            _windowsMessage = "Update history could not be saved. Automatic checks paused for this session.";
            ApplyUpdateTimer();
        }
        RefreshWindowsControls();
    }

    private void RefreshWindowsControls()
    {
        if (_closed) return;
        if (_startupSummary is not null)
            _startupSummary.Text = _startupState switch
            {
                PreviewStartup.State.Enabled => "Start on Windows sign-in: registered for this preview. Windows may disable it in Startup Apps.",
                PreviewStartup.State.Conflict => "Startup entry differs from the preview command; it will not be overwritten.",
                PreviewStartup.State.Disabled when PreviewStartup.IsInstalled => "Start on Windows sign-in: off.",
                PreviewStartup.State.Disabled => "Start on Windows sign-in: available only from the isolated per-user installer.",
                _ => "Startup registration unavailable."
            };
        if (_startupMode is not null)
        {
            _startupMode.Content = _startupState == PreviewStartup.State.Enabled ? "Remove startup entry" : "Enable start on sign-in";
            _startupMode.IsEnabled = !PreviewBootDiagnostics.Enabled &&
                (_startupState == PreviewStartup.State.Enabled || (_startupState == PreviewStartup.State.Disabled && PreviewStartup.IsInstalled));
        }
        if (_updateSummary is not null)
        {
            string Format(DateTimeOffset? value) => value?.ToLocalTime().ToString("g") ?? "Not yet";
            _updateSummary.Text = $"Checks: {(_updatePreferences.AutomaticChecks && _scheduleStorageHealthy ? "Automatic · daily" : "Manual only")}\n" +
                $"Last attempt: {Format(_updatePreferences.LastAttempt)} · Last fresh feed: {Format(_updatePreferences.LastSuccess)}\n" +
                $"Next automatic check: {(_updatePreferences.AutomaticChecks && _scheduleStorageHealthy ? Format(_updatePreferences.NextCheck) : "Off")}" +
                (_updatePreferences.ConsecutiveFailures > 0 ? $" · retry backoff ({_updatePreferences.ConsecutiveFailures} failures)" : "") +
                (_windowsMessage is null ? "" : "\n" + _windowsMessage);
        }
        if (_updateMode is not null)
        {
            _updateMode.Content = _updatePreferences.AutomaticChecks && _scheduleStorageHealthy ? "Use manual checks" : "Enable daily checks";
            _updateMode.IsEnabled = !PreviewBootDiagnostics.Enabled;
        }
        if (_notificationMode is not null)
        {
            _notificationMode.Content = _updatePreferences.Notifications ? "Disable update notifications" : "Enable update notifications";
            _notificationMode.IsEnabled = !PreviewBootDiagnostics.Enabled;
        }
    }

    private void DetachWindowsControls()
    {
        _updateSummary = _startupSummary = null;
        _updateMode = _notificationMode = _startupMode = null;
    }

    private void StopWindowsIntegration()
    {
        _updateTimer.Stop();
        _updateTimer.Tick -= UpdateTimer_Tick;
        _updateTray.Dispose();
        DetachWindowsControls();
    }
}
