using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Explicit local scan, candidate review, and separate application launch.
/// No app or network request starts on construction.</summary>
internal sealed class CompanionLaunchPanel : UserControl, IDisposable
{
    private readonly Window _owner;
    private readonly PreviewAccountHost _account;
    private readonly string _id;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TextBlock _status = Label("Not scanned.");
    private readonly TextBlock _detail = Label("Choose an existing installation.");
    private readonly ComboBox _choices = new() { Header = "Detected installations", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _scan, _open, _withAccount;
    private Button? _legacy;
    private bool _busy, _closed;
    private bool _scanIncomplete;
    public bool IsCold => !_busy && _choices.ItemsSource is null;

    public CompanionLaunchPanel(Window owner, PreviewAccountHost account, string id, bool ownScan = true)
    {
        _owner = owner; _account = account; _id = id;
        _scan = Command("Find installed program", () => _ = ScanAsync());
        _open = Command("Review and open separately", () => _ = LaunchAsync(false));
        _withAccount = Command("Open with Toolkit account", () => _ = LaunchAsync(true));
        _choices.SelectionChanged += (_, _) => Update();
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        var stack = new StackPanel { Spacing = 10 };
        if (ownScan) stack.Children.Add(_scan);
        stack.Children.Add(_status); stack.Children.Add(_choices); stack.Children.Add(_detail); stack.Children.Add(_open);
        if (id == "auto-draft")
        {
            stack.Children.Add(_withAccount);
            stack.Children.Add(Label("Account transfer is locked until an approved Auto Drafting signing certificate is configured. Sign in inside the existing app meanwhile."));
        }
        if (id == "folder-manager")
        {
            _legacy = Command("Review an older Folder Manager folder…", () => _ = PickLegacyAsync());
            stack.Children.Add(_legacy);
        }
        Content = stack;
        Update();
    }

    private static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    private static Button Command(string caption, Action action)
    {
        var button = new Button { Content = caption, HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyButtonStyle"] };
        button.Click += (_, _) => action();
        return button;
    }

    public void SetCandidates(CompanionScan scan)
    {
        if (_closed) return;
        _scanIncomplete = scan.Incomplete;
        _choices.ItemsSource = scan.Candidates;
        _choices.SelectedIndex = scan.Candidates.Count == 1 ? 0 : -1;
        _status.Text = scan.Candidates.Count == 0 ? "No matching local installation found. Open the official installed app from Windows if available." :
            $"{scan.Candidates.Count} known installation(s) found. Choose the intended copy.";
        if (scan.Incomplete) _status.Text += " Some evidence was incomplete or conflicting; launch is blocked pending review.";
        Update();
    }

    private async Task ScanAsync()
    {
        if (_closed || _busy || PreviewBootDiagnostics.Enabled) return;
        _busy = true; _status.Text = "Checking known Windows registration…"; Update();
        try
        {
            var scan = await Task.Run(() => WindowsCompanionBridge.Find(_id), _lifetime.Token);
            if (_closed) return;
            SetCandidates(scan);
            if (_id == "folder-manager")
            {
                var config = await Task.Run(WindowsRoadProDiagnostics.FolderManagerSettings, _lifetime.Token);
                if (!_closed) _status.Text += $"\nShared v7 settings: {config.Modern}. Legacy config: {config.Legacy}.";
            }
        }
        catch (Exception) { if (!_closed) _status.Text = "Local scan unavailable. Existing programs and settings were not modified."; }
        finally { _busy = false; if (!_closed) Update(); }
    }

    private async Task PickLegacyAsync()
    {
        if (_closed || _busy || PreviewBootDiagnostics.Enabled) return;
        _busy = true; Update();
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_owner));
            var folder = await picker.PickSingleFolderAsync();
            if (_closed || folder is null) return;
            var candidate = await Task.Run(() => WindowsCompanionBridge.ReviewLegacy(folder.Path), _lifetime.Token);
            if (_closed) return;
            if (candidate is null) _status.Text = "This folder did not contain a safe matching legacy executable and HTA version header. Nothing changed.";
            else SetCandidates(new([candidate], false));
        }
        catch (Exception) { if (!_closed) _status.Text = "Legacy folder review unavailable."; }
        finally { _busy = false; if (!_closed) Update(); }
    }

    private async Task LaunchAsync(bool transfer)
    {
        if (_closed || _busy || _scanIncomplete || PreviewBootDiagnostics.Enabled ||
            _choices.SelectedItem is not CompanionCandidate candidate ||
            (candidate.Id == "autocad" && candidate.Compatibility != CadCompatibility.SupportedSeries)) return;
        var controller = transfer ? _account.Controller : null;
        string? identity = controller?.View.Identity?.Id;
        if (transfer && (candidate.Id != "auto-draft" || !WindowsPublisherTrust.HasApprovedAutoDraftPublisher ||
            identity is null || controller?.View.TesterAuthorized != true))
        { _status.Text = "Account handoff is unavailable; open the app separately and sign in there."; return; }
        _busy = true; _status.Text = "Reviewing the selected executable…"; Update();
        var token = _lifetime.Token;
        try
        {
            var reviewed = await Task.Run(() => WindowsCompanionBridge.Review(candidate), token);
            if (_closed) return;
            if (reviewed is null || (transfer && reviewed.PublisherPin is null))
            { _status.Text = "Installation changed or required trust evidence is unavailable. Scan again."; return; }
            if (XamlRoot is null) return;
            var dialog = new ContentDialog
            {
                Title = transfer ? "Open with one-time account code?" : "Open existing application?",
                Content = new ScrollViewer { MaxHeight = 260, Content = Label(
                    candidate.Name + "\n" + candidate.Path + "\nVersion: " + (candidate.Version ?? "unknown") +
                    "\nSHA-256: " + reviewed.Sha256 +
                    (transfer ? "\nApproved signer certificate: " + reviewed.PublisherPin + "\nThe app will receive a short-lived code on its command line, not your Toolkit bearer." :
                        "\nThis checks the selected local file, not publisher authenticity. Continue only if you recognize and trust this installed program. No account code is sent.") +
                    "\nThe application opens in its own window and uses its own settings. No installation is performed.") },
                PrimaryButtonText = "Open", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || _closed) { if (!_closed) _status.Text = "Launch cancelled."; return; }
            string? code = null;
            if (transfer)
            {
                if (controller!.View.Identity?.Id != identity || !controller.View.TesterAuthorized) { _status.Text = "Account changed; sign-in not transferred."; return; }
                // Request only after final confirmation. No code is retained, logged, copied, or persisted.
                var result = await controller.RequestAppCodeAsync("auto-draft", token);
                if (_closed) return;
                if (result is not ProtocolResult<AppSignInCode>.Success ok ||
                    controller.View.Identity?.Id != identity || !controller.View.TesterAuthorized)
                { _status.Text = "One-time account code unavailable. Nothing was launched."; return; }
                code = ok.Value.Code;
            }
            _status.Text = "Starting reviewed application…";
            var outcome = await Task.Run(() => WindowsCompanionBridge.Launch(reviewed, code,
                token, transfer ? () => controller!.View.Identity?.Id == identity && controller!.View.TesterAuthorized : null), token);
            if (!_closed) _status.Text = outcome switch
            {
                LaunchOutcome.Started => "Launch requested. Continue in the separate application window.",
                LaunchOutcome.AlreadyRunning => "A matching program is already running. Use that window; no process was closed.",
                LaunchOutcome.Changed => "The executable or registration changed. Scan and review again.",
                LaunchOutcome.Blocked => "Windows or account trust policy denied this launch. No security settings were changed.",
                _ => "The program could not be opened. Use its official Start menu shortcut."
            };
        }
        catch (OperationCanceledException) { if (!_closed) _status.Text = "Launch cancelled."; }
        catch (Exception) { if (!_closed) _status.Text = "Launch could not be completed. No installer was run."; }
        finally { _busy = false; if (!_closed) Update(); }
    }

    private void Update()
    {
        if (_closed) return;
        var chosen = _choices.SelectedItem as CompanionCandidate;
        _detail.Text = chosen is null ? "Select an installation." :
            chosen.Path + "\n" + (chosen.Series is not null
                ? $"Series {chosen.Series} · {chosen.Compatibility}. Compatibility is not a plugin-load test."
                : $"Version {chosen.Version ?? "unknown"} · {(chosen.Legacy ? "legacy copy; original files retained" : "registered local program")}");
        bool enabled = !_busy && !PreviewBootDiagnostics.Enabled;
        _scan.IsEnabled = enabled; _choices.IsEnabled = enabled;
        _open.IsEnabled = enabled && !_scanIncomplete && chosen is not null &&
            (chosen.Id != "autocad" || chosen.Compatibility == CadCompatibility.SupportedSeries);
        _withAccount.IsEnabled = _open.IsEnabled && _id == "auto-draft" && WindowsPublisherTrust.HasApprovedAutoDraftPublisher;
        if (_legacy is not null) _legacy.IsEnabled = enabled;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true; _lifetime.Cancel(); _lifetime.Dispose();
    }
}
