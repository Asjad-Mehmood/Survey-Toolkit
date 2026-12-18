using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Contracts;
using Windows.System;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Native account screen. No endpoint is contacted until an explicit user action.
/// Never displays or stores the bearer/password/poll token; no raw server error messages.</summary>
internal sealed class AccountPane : UserControl, IDisposable
{
    private readonly PreviewAccountHost _host;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly StackPanel _body = new() { Spacing = 16, MaxWidth = 760, Padding = new Thickness(24, 18, 24, 28) };
    private readonly TextBlock _status = Text("", 15, true);
    private readonly TextBlock _message = Text("");
    private readonly StackPanel _actions = new() { Spacing = 12 };
    private bool _busy, _closed;
    private SessionState? _renderedState;
    private bool _renderedIdentity;
    private string _email = "";

    public AccountPane(PreviewAccountHost host)
    {
        _host = host;
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        _body.Children.Add(Text("Account", 30, true));
        _body.Children.Add(Text("Sign in to SurveyX Digital, check access and manage an optional saved session."));
        _body.Children.Add(Card(_status, _message));
        _body.Children.Add(_actions);
        _body.Children.Add(Card(Text("Embedded web sessions", 18, true),
            Text("Clearing web sessions closes all embedded tools and their private browser session. Export important work first. This does not sign you out of your separate desktop browser."),
            ButtonFor("Clear embedded web sessions", () => _ = ClearWebSessionsAsync())));
        Content = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Render();
        _timer.Tick += Tick;
        _timer.Start();
    }

    private void Tick(object? sender, object args)
    {
        if (!_closed && !_busy)
        {
            var view = _host.Controller?.View;
            if (view?.State != _renderedState || (view?.Identity is not null) != _renderedIdentity) Render();
            else ShowStatus(view);
        }
    }

    private void ShowStatus(SessionView? view)
    {
        if (view is null) { _status.Text = "Offline preview · account connection disabled"; return; }
        string state = view.State switch
        {
            SessionState.SignedIn when view.TesterAuthorized => "Signed in · tester access verified",
            SessionState.SignedIn when view.PermissionFresh => "Signed in · tester access not granted",
            SessionState.SignedIn => "Signed in · permission check expired",
            SessionState.Offline => "Offline · tester access unavailable",
            SessionState.Unverified => "Permission not verified",
            SessionState.VerificationRequired => "Email verification required",
            SessionState.DevicePending => "Waiting for browser approval",
            _ => "Signed out"
        };
        string saved = view.SavedSession switch
        {
            SavedSessionState.Saved => "Saved session protected on this PC",
            SavedSessionState.NotSaved => "No saved session",
            SavedSessionState.Unavailable => "Saved session unavailable · forget or retry removal",
            _ => "Saved session not checked"
        };
        _status.Text = state + "\n" + saved;
    }

    private void Render()
    {
        if (_closed) return;
        var controller = _host.Controller;
        var view = controller?.View;
        _renderedState = view?.State;
        _renderedIdentity = view?.Identity is not null;
        ShowStatus(view);
        ClearPasswords(_actions);
        _actions.Children.Clear();
        if (controller is null)
        {
            _actions.Children.Add(Card(Text("Website connection", 18, true),
                Text("The internal preview starts offline. Enabling account controls permits explicit requests to www.surveyxdigital.com. No credential will be sent until you choose an account action."),
                ButtonFor("Enable account connection", () =>
                {
                    _message.Text = _host.Enable() ? "Account connection enabled." : "Live account actions are disabled in this test run.";
                    Render();
                }, primary: true)));
            return;
        }

        if (view!.Identity is { } identity)
        {
            _actions.Children.Add(Card(Text("Your account", 18, true), Text(identity.Name, 17, true), Text(identity.Email),
                AsyncButton("Refresh account permission", ct => controller.RefreshPermissionAsync(ct), primary: true),
                AsyncButton("Remember this session on this PC", ct => controller.SaveCurrentSessionAsync(ct)),
                AsyncButton("Forget saved session", ct => controller.ForgetSavedSessionAsync(ct)),
                ButtonFor("Sign out", () => _ = SignOutAsync(controller))));
            _actions.Children.Add(Card(Text("Account security", 18, true), Text("Remembering uses Windows user-scoped encryption. No password, account profile or tester permission is stored. Restoring always requires an online check.")));
            return;
        }

        if (view.State == SessionState.VerificationRequired)
        {
            var code = new TextBox { Header = "Email verification code", MaxLength = 32 };
            _actions.Children.Add(Card(Text("Verify your email", 18, true), Text("Check the email address used during sign-in."),
                code, ButtonFor("Verify", () =>
                {
                    string submittedCode = code.Text.Trim();
                    code.Text = "";
                    _ = ExecuteAsync(ct => controller.VerifyAsync(submittedCode, ct));
                }, primary: true),
                AsyncButton("Resend code", ct => controller.ResendAsync(ct)),
                AsyncButton("Cancel", ct => controller.LogoutAsync(ct))));
            return;
        }

        if (view is { State: SessionState.DevicePending, Device: { } device })
        {
            _actions.Children.Add(Card(Text("Continue in your browser", 18, true),
                Text("Enter this code on the approved SurveyX sign-in page."), Text(device.Code, 26, true),
                ButtonFor("Open SurveyX sign-in", async () =>
                {
                    if (_busy || _closed || controller.View.Device is not { } current || current.Url != device.Url) return;
                    try
                    {
                        bool opened = await Launcher.LaunchUriAsync(current.Url);
                        if (!_closed) _message.Text = opened ? "Browser opened. Approve sign-in, then check status." : "Could not open your browser.";
                    }
                    catch (Exception) { if (!_closed) _message.Text = "Could not open your browser."; }
                }, primary: true),
                AsyncButton("Check approval", ct => controller.PollDeviceAsync(ct)),
                AsyncButton("Cancel browser sign-in", ct => controller.LogoutAsync(ct))));
            return;
        }

        var email = new TextBox { Header = "Email", Text = _email, MaxLength = 320 };
        email.TextChanged += (_, _) => _email = email.Text;
        var password = new PasswordBox { Header = "Password", MaxLength = 1024, PasswordRevealMode = PasswordRevealMode.Hidden };
        var name = new TextBox { Header = "Name (for creating a new account)", MaxLength = 120 };
        var organization = new TextBox { Header = "Organization (optional, registration only)", MaxLength = 120 };
        _actions.Children.Add(Card(Text("Sign in with email", 18, true), email, password,
            ButtonFor("Sign in", () =>
            {
                string e = email.Text.Trim(), p = password.Password;
                password.Password = "";
                if (e.Length == 0 || p.Length == 0) { _message.Text = "Enter email and password."; return; }
                _ = ExecuteAsync(ct => controller.LoginAsync(e, p, ct));
            }, primary: true),
            ButtonFor("Request password reset email", () =>
            {
                string submittedEmail = email.Text.Trim();
                password.Password = "";
                if (submittedEmail.Length == 0) { _message.Text = "Enter your email."; return; }
                _ = ExecuteAsync(ct => controller.ForgotPasswordAsync(submittedEmail, ct));
            }),
            new Expander
            {
                Header = "Create a SurveyX account",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = Stack(name, organization, ButtonFor("Create account", () =>
                {
                    string e = email.Text.Trim(), p = password.Password, n = name.Text.Trim(), o = organization.Text.Trim();
                    password.Password = "";
                    if (e.Length == 0 || p.Length == 0 || n.Length == 0) { _message.Text = "Enter your name, email and password."; return; }
                    _ = ExecuteAsync(ct => controller.RegisterAsync(n, e, p, o.Length == 0 ? null : o, ct));
                }))
            }));
        _actions.Children.Add(Card(Text("Other sign-in options", 18, true),
            AsyncButton("Start browser sign-in", ct => controller.StartDeviceAsync(ct)),
            AsyncButton("Restore saved session", ct => controller.RestoreSavedSessionAsync(ct)),
            AsyncButton("Forget saved session", ct => controller.ForgetSavedSessionAsync(ct))));
    }

    private async Task SignOutAsync(AccountSessionController controller)
    {
        if (_closed || _busy || XamlRoot is null) return;
        try
        {
            var dialog = new ContentDialog { Title = "Sign out of Toolkit?",
                Content = "This closes private embedded web sessions. Save or export any open work first. Your external browser is not affected.",
                PrimaryButtonText = "Sign out", CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || _closed) return;
            _host.ClearWebSessions();
            await ExecuteAsync(ct => controller.LogoutAsync(ct), signingOut: true);
        }
        catch (Exception) { if (!_closed) _message.Text = "Sign-out could not be confirmed."; }
    }

    private async Task ClearWebSessionsAsync()
    {
        if (_closed || _busy || PreviewBootDiagnostics.Enabled || XamlRoot is null) return;
        try
        {
            var dialog = new ContentDialog { Title = "Clear all embedded sessions?",
                Content = "Unsaved web workspace edits and in-progress exports may be lost. Your external browser is not affected.",
                PrimaryButtonText = "Clear sessions", CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && !_closed)
            {
                _host.ClearWebSessions();
                _message.Text = "Embedded sessions cleared. Open the tools again as needed.";
            }
        }
        catch (Exception) { if (!_closed) _message.Text = "Could not confirm session clearing."; }
    }

    private Button AsyncButton(string label, Func<CancellationToken, Task<SessionOutcome>> operation, bool primary = false) =>
        ButtonFor(label, () => _ = ExecuteAsync(operation), primary);

    private async Task ExecuteAsync(Func<CancellationToken, Task<SessionOutcome>> operation, bool signingOut = false)
    {
        if (_busy || _closed) return;
        _busy = true;
        // Disable every form and button while work runs. Disk and network I/O stay off UI thread.
        _actions.IsHitTestVisible = false;
        _actions.Opacity = 0.65;
        SetControlsEnabled(_actions, false);
        _message.Text = "Working…";
        var token = _lifetime.Token;
        try
        {
            var result = await Task.Run(() => operation(token), token);
            if (!_closed) _message.Text = signingOut && result.Action != SessionAction.Completed
                ? "Local account is signed out if sign-out was started; server revocation or saved-token removal was not confirmed. " + Describe(result)
                : Describe(result);
        }
        catch (OperationCanceledException) { if (!_closed) _message.Text = "Request cancelled."; }
        catch (Exception) { if (!_closed) _message.Text = "Account action unavailable. No error details were retained."; }
        finally
        {
            _busy = false;
            if (!_closed)
            {
                _actions.IsHitTestVisible = true;
                _actions.Opacity = 1;
                Render();
            }
        }
    }

    private static string Describe(SessionOutcome result) => result.Action switch
    {
        SessionAction.Completed => "Account action completed.",
        SessionAction.VerificationRequired => "A verification step is required.",
        SessionAction.DevicePending => "Waiting for browser approval.",
        SessionAction.PollTooSoon => "Wait at least three seconds before checking again.",
        SessionAction.Busy => "Another account action is running.",
        SessionAction.Cancelled or SessionAction.Superseded => "Action cancelled or replaced.",
        _ => result.Failure switch
        {
            ProtocolFailure.SessionStorageUnavailable => "Saved-session storage could not be updated. Try Forget saved session again; if removal failed, the old credential may still exist. Do not restore it until resolved.",
            ProtocolFailure.InvalidRequest => "Check the input or select an available account action.",
            ProtocolFailure.Unauthorized => "Sign-in or session verification was rejected.",
            ProtocolFailure.Forbidden => "Access is not currently verified.",
            ProtocolFailure.NetworkUnavailable or ProtocolFailure.TimedOut or ProtocolFailure.ServiceUnavailable => "The website could not complete the request. Tester access is not granted by an offline session.",
            ProtocolFailure.ExpiredOrDenied => "The request expired or was denied. Start again.",
            _ => "The action could not be completed. Please try again."
        }
    };

    private static void ClearPasswords(DependencyObject parent)
    {
        if (parent is PasswordBox password) password.Password = "";
        if (parent is Panel panel)
            foreach (var element in panel.Children) ClearPasswords(element);
        if (parent is Border border && border.Child is { } child) ClearPasswords(child);
        if (parent is ContentControl content && content.Content is DependencyObject inner) ClearPasswords(inner);
    }

    private static void SetControlsEnabled(DependencyObject parent, bool enabled)
    {
        if (parent is Control control) control.IsEnabled = enabled;
        if (parent is Panel panel)
            foreach (var element in panel.Children) SetControlsEnabled(element, enabled);
        if (parent is Border border && border.Child is { } child) SetControlsEnabled(child, enabled);
        if (parent is ContentControl content && content.Content is DependencyObject inner) SetControlsEnabled(inner, enabled);
    }

    private static TextBlock Text(string value, double size = 14, bool strong = false) => new()
    {
        Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = strong ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal
    };
    private static StackPanel Stack(params UIElement[] elements)
    {
        var stack = new StackPanel { Spacing = 10 };
        foreach (var e in elements) stack.Children.Add(e);
        return stack;
    }
    private static Border Card(params UIElement[] elements) => new()
    {
        Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyCardStyle"], Child = Stack(elements)
    };
    private static Button ButtonFor(string label, Action click, bool primary = false)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left };
        if (primary) button.Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyPrimaryButtonStyle"];
        button.Click += (_, _) => click();
        return button;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _timer.Stop();
        _timer.Tick -= Tick;
        _lifetime.Cancel();
        _lifetime.Dispose();
        _email = "";
        ClearPasswords(_actions);
        _actions.Children.Clear();
    }
}
