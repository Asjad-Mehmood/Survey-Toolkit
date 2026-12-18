using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Contracts;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>"Your SurveyX Digital account", as the Flutter Toolkit's sign-in card (lib/src/screens/sign_in_card.dart):
/// sign in or create an account, confirm the emailed code, sign in with the browser (Google works), forgot the
/// password; signed in: who, and Sign out. The sign-in is kept on this PC, encrypted for this Windows user.</summary>
internal sealed partial class ToolkitWindow
{
    private string _accountStep = "signin"; // signin, register
    private string _accountInfo = "";
    private bool _accountBusy;
    private CancellationTokenSource? _devicePoll;

    // the boxes live across redraws, so what is typed stays while the card is busy
    // what is typed, kept across redraws (each redraw makes new boxes); the password only until it is used
    private string _nameText = "", _emailText = "", _companyText = "", _codeText = "", _passwordText = "";

    private TextBox Field(string placeholder, Func<string> get, Action<string> set)
    {
        var b = Boxed(new TextBox { Text = get() }, placeholder);
        b.TextChanged += (_, _) => set(b.Text);
        return b;
    }

    private PasswordBox PasswordField(string placeholder)
    {
        var b = Boxed(new PasswordBox { Password = _passwordText }, placeholder);
        b.PasswordChanged += (_, _) => _passwordText = b.Password;
        return b;
    }

    /// <summary>The whole window before signing in (sign_in_screen.dart): the logo, the name, the account card and the version.</summary>
    private UIElement SignInScreen(bool checking)
    {
        var column = new StackPanel { MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
        var logo = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Center, Child = new Image { Source = Logo(), Width = 52, Height = 52 } };
        column.Children.Add(logo);
        var title = Ui.Text("Survey Toolkit", 20, _t.Ink, FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 16, 0, 0);
        column.Children.Add(title);
        var sub = Ui.Text("Every survey tool from SurveyX Digital, always up to date", 14, _t.Muted);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        sub.Margin = new Thickness(0, 4, 0, 24);
        column.Children.Add(sub);
        if (checking)
        {
            var wait = new StackPanel { Spacing = 14, Padding = new Thickness(32) };
            wait.Children.Add(new ProgressRing { IsActive = true, Width = 24, Height = 24, Foreground = B(_t.Action) });
            var tb = Ui.Text("Checking your sign-in…", 13, _t.Muted);
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            wait.Children.Add(tb);
            column.Children.Add(Ui.Card(_t, wait, raised: false));
        }
        else column.Children.Add(AccountCard());
        var version = Ui.Text($"Version {PreviewBuild.Version} · SurveyX Digital", 12, _t.Muted);
        version.HorizontalAlignment = HorizontalAlignment.Center;
        version.Margin = new Thickness(0, 18, 0, 0);
        column.Children.Add(version);

        var g = new Grid { Background = B(_t.Background) };
        g.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(16, 32, 16, 32), Child = column }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var theme = Ui.IconButton(_t, _t.Dark ? "\uE706" : "\uE708", _t.Dark ? "Light mode" : "Dark mode", (_, _) =>
        {
            _t = new ToolkitTheme(!_t.Dark);
            _store.Write(ThemeKey, _t.Dark ? "dark" : "light");
            Render();
        });
        theme.HorizontalAlignment = HorizontalAlignment.Right;
        theme.VerticalAlignment = VerticalAlignment.Top;
        theme.Margin = new Thickness(0, 6, 6, 0);
        g.Children.Add(theme);
        return g;
    }

    /// <summary>A 32 px text box with 8 px corners and the hint inside (theme.dart inputDecorationTheme).</summary>
    private T Boxed<T>(T box, string placeholder) where T : Control
    {
        box.Height = 34;
        box.MinHeight = 34;
        box.FontSize = 13;
        box.FontFamily = ToolkitTheme.Text;
        box.CornerRadius = new CornerRadius(8);
        box.Padding = new Thickness(12, 7, 10, 6);
        box.Background = B(_t.Card);
        box.BorderBrush = B(_t.Line);
        box.Resources["TextControlBorderBrushPointerOver"] = B(_t.Line);
        box.Resources["TextControlBorderBrushFocused"] = B(_t.Action);
        box.Resources["TextControlBackgroundFocused"] = B(_t.Card);
        box.Resources["TextControlBackgroundPointerOver"] = B(_t.Card);
        box.Resources["TextControlPlaceholderForeground"] = B(_t.Muted);
        if (box is TextBox tb) tb.PlaceholderText = placeholder;
        if (box is PasswordBox pb) pb.PlaceholderText = placeholder;
        return box;
    }

    /// <summary>"Your SurveyX Digital account" (sign_in_card.dart): sign in or create an account, the emailed code,
    /// the browser sign-in (Google works) and Forgot the password.</summary>
    private UIElement AccountCard()
    {
        var c = _account.Controller;
        var card = new StackPanel { Spacing = 12 };
        card.Children.Add(Ui.Text("Your SurveyX Digital account", 14, _t.Ink, FontWeights.SemiBold));
        if (c is null && !_sample)
        {
            card.Children.Add(Ui.Text("The account can't be reached just now.", 13, _t.Muted, wrap: true));
            return Ui.Card(_t, card, padding: new Thickness(16), raised: false);
        }
        var v = c?.View;
        if (c is not null && v!.State == SessionState.VerificationRequired)
        {
            card.Children.Add(Ui.Text($"We sent a 6-digit code to {v.VerificationDestination}. Type it here to confirm your email. Not there? Look in Spam.", 13, _t.Muted, wrap: true));
            card.Children.Add(Field("Code", () => _codeText, v => _codeText = v));
            card.Children.Add(Wide(Ui.Filled(_t, _accountBusy ? "Confirming…" : "Confirm", null, (_, _) => _ = AccountAsync(async () => Failure(await c.VerifyAsync(_codeText.Trim(), _life.Token))), enabled: !_accountBusy)));
            var more = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            more.Children.Add(Ui.Quiet(_t, "Send a new code", null, (_, _) => _ = AccountAsync(async () => Failure(await c.ResendAsync(_life.Token)) ?? "A new code is on its way.")));
            more.Children.Add(Ui.Quiet(_t, "Back", null, (_, _) => _ = AccountAsync(async () => { await c.LogoutAsync(_life.Token); return null; })));
            card.Children.Add(more);
        }
        else if (c is not null && v is { State: SessionState.DevicePending, Device: { } device })
        {
            card.Children.Add(Ui.Text("Your browser is open at surveyxdigital.com. Sign in there (Google works), then confirm this code:", 13, _t.Muted, wrap: true));
            var code = Ui.Text(device.Code, 26, _t.Ink, FontWeights.Bold, family: Mono);
            code.IsTextSelectionEnabled = true;
            code.HorizontalAlignment = HorizontalAlignment.Center;
            card.Children.Add(new Border { Background = B(_t.CardSoft), CornerRadius = new CornerRadius(8), Padding = new Thickness(18, 12, 18, 12), Child = code });
            var wait = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            wait.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16, Foreground = B(_t.Action) });
            wait.Children.Add(Ui.Text("Waiting for the browser…", 13, _t.Muted));
            card.Children.Add(wait);
            var more = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            more.Children.Add(Ui.Quiet(_t, "Open the browser again", "\uE8A7", (_, _) => OpenDeviceUrl(device.Url)));
            more.Children.Add(Ui.Quiet(_t, "Cancel", null, (_, _) => { _devicePoll?.Cancel(); _ = AccountAsync(async () => { await c.LogoutAsync(_life.Token); return null; }); }));
            card.Children.Add(more);
        }
        else
        {
            card.Children.Add(Ui.Text("Sign in with your SurveyX Digital account, or create one for free. One account works on surveyxdigital.com and in all our programs, and the programs you open from here are signed in for you.", 13, _t.Muted, wrap: true));
            card.Children.Add(StretchSegments([("signin", "Sign in"), ("register", "Create an account")], _accountStep, id => { _accountStep = id; _accountInfo = ""; Render(); }));
            if (_accountStep == "register") card.Children.Add(Field("Your name", () => _nameText, v => _nameText = v));
            card.Children.Add(Field("Email", () => _emailText, v => _emailText = v));
            card.Children.Add(PasswordField(_accountStep == "register" ? "Password (at least 8 characters)" : "Password"));
            if (_accountStep == "register") card.Children.Add(Field("Company (optional)", () => _companyText, v => _companyText = v));
            card.Children.Add(Wide(Ui.Filled(_t, _accountBusy ? "Please wait…" : _accountStep == "signin" ? "Sign in" : "Create the account", null, (_, _) =>
            {
                string e = _emailText.Trim(), p = _passwordText;
                _ = AccountAsync(async () =>
                {
                    if (c is null) return "Signing in is switched off in this preview.";
                    if (e.Length == 0 || p.Length == 0) return "Type your email and password.";
                    var outcome = _accountStep == "signin"
                        ? await c.LoginAsync(e, p, _life.Token)
                        : await c.RegisterAsync(_nameText.Trim(), e, p, string.IsNullOrWhiteSpace(_companyText) ? null : _companyText.Trim(), _life.Token);
                    if (outcome.Action is SessionAction.Completed or SessionAction.VerificationRequired) _passwordText = "";
                    return outcome.Action == SessionAction.VerificationRequired ? null : Failure(outcome);
                });
            }, enabled: !_accountBusy)));
            var browser = Ui.Outlined(_t, "Sign in with the browser (Google)", ToolkitTheme.OpenInBrowserIcon, (_, _) => { if (c is not null) _ = StartDeviceAsync(c); }, enabled: !_accountBusy);
            card.Children.Add(Wide(browser));
            var forgot = Ui.Quiet(_t, "Forgot the password?", null, (_, _) => _ = AccountAsync(async () =>
            {
                if (c is null) return "Signing in is switched off in this preview.";
                if (_emailText.Trim().Length == 0) return "Type your email first.";
                await c.ForgotPasswordAsync(_emailText.Trim(), _life.Token);
                return "If that email has an account, a link to set a new password is on its way.";
            }));
            forgot.HorizontalAlignment = HorizontalAlignment.Left;
            card.Children.Add(forgot);
        }
        if (_accountInfo.Length > 0) card.Children.Add(Ui.Notice(_t, _accountInfo));
        return Ui.Card(_t, card, padding: new Thickness(16), raised: false);
    }

    private static Button Wide(Button b)
    {
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (b.Content is StackPanel row) row.HorizontalAlignment = HorizontalAlignment.Center;
        b.HorizontalContentAlignment = HorizontalAlignment.Center;
        return b;
    }

    /// <summary>Two choices across the whole card, the chosen one navy (sign_in_card.dart's SegmentedButton).</summary>
    private UIElement StretchSegments(IReadOnlyList<(string Id, string Label)> parts, string chosen, Action<string> pick)
    {
        var g = new Grid();
        for (int i = 0; i < parts.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (id, label) = parts[i];
            bool on = id == chosen, first = i == 0, last = i == parts.Count - 1;
            var b = new Button
            {
                Content = Ui.Text(label, 13, on ? _t.OnAction : _t.Ink, FontWeights.Medium),
                Background = B(on ? _t.Action : _t.CardSoft), BorderBrush = B(on ? _t.Action : _t.Line),
                BorderThickness = new Thickness(first ? 1 : 0, 1, 1, 1), Height = 32, HorizontalAlignment = HorizontalAlignment.Stretch,
                CornerRadius = first ? new CornerRadius(16, 0, 0, 16) : last ? new CornerRadius(0, 16, 16, 0) : new CornerRadius(0),
            };
            b.Resources["ButtonBackgroundPointerOver"] = B(on ? _t.Action : Blend(_t.CardSoft, _t.Ink, 0.05));
            b.Resources["ButtonBackgroundPressed"] = B(on ? _t.Action : Blend(_t.CardSoft, _t.Ink, 0.08));
            b.Resources["ButtonBorderBrushPointerOver"] = B(on ? _t.Action : _t.Line);
            b.Click += (_, _) => pick(id);
            Grid.SetColumn(b, i);
            g.Children.Add(b);
        }
        return g;
    }

    private static string? Failure(SessionOutcome o) => o.Action switch
    {
        SessionAction.Completed or SessionAction.VerificationRequired or SessionAction.DevicePending or SessionAction.Superseded or SessionAction.PollTooSoon => null,
        SessionAction.Busy => "Still working on the last request. Try again in a moment.",
        SessionAction.Cancelled => null,
        _ => o.Failure switch
        {
            ProtocolFailure.Unauthorized => "That email and password don't match an account.",
            ProtocolFailure.Forbidden => "This account can't sign in to the Toolkit.",
            ProtocolFailure.NetworkUnavailable or ProtocolFailure.TimedOut => "Could not reach surveyxdigital.com. Check your connection and try again.",
            ProtocolFailure.ExpiredOrDenied => "That code has expired or was refused. Start again.",
            ProtocolFailure.SessionStorageUnavailable => "Signed in, but the sign-in couldn't be kept on this PC.",
            _ => "That didn't work. Check what you typed and try again.",
        },
    };

    /// <summary>Runs an account step with the card busy, then keeps the sign-in on this PC and redraws.</summary>
    private async Task AccountAsync(Func<Task<string?>> step)
    {
        if (_accountBusy) return;
        _accountBusy = true;
        _accountInfo = "";
        Render();
        try
        {
            _accountInfo = await step() ?? "";
            if (_account.Controller is { View.State: SessionState.SignedIn } c) await c.SaveCurrentSessionAsync(_life.Token);
        }
        catch (OperationCanceledException) { }
        finally
        {
            _accountBusy = false;
            Render();
        }
    }

    private async Task StartDeviceAsync(AccountSessionController c)
    {
        await AccountAsync(async () => Failure(await c.StartDeviceAsync(_life.Token)));
        if (c.View.Device is not { } device) return;
        OpenDeviceUrl(device.Url);
        _devicePoll?.Cancel();
        var poll = _devicePoll = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        try
        {
            while (!poll.IsCancellationRequested && c.View.State == SessionState.DevicePending)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), poll.Token);
                var o = await c.PollDeviceAsync(poll.Token);
                if (o.Action is SessionAction.Completed || c.View.State != SessionState.DevicePending)
                {
                    _accountInfo = Failure(o) ?? "";
                    if (c.View.State == SessionState.SignedIn) await c.SaveCurrentSessionAsync(_life.Token);
                    break;
                }
            }
        }
        catch (OperationCanceledException) { }
        Render();
    }

    private static void OpenDeviceUrl(Uri url)
    {
        if (url.Scheme == Uri.UriSchemeHttps && (SurveyX.Toolkit.Tools.SiteHosts.Site.Contains(url.Host) || SurveyX.Toolkit.Tools.SiteHosts.Auth.Contains(url.Host)))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>After signing out, the web apps open fresh (not signed in) next time.</summary>
    private void ClearWebApps()
    {
        foreach (var key in _keptPages.Keys.Where(k => k.StartsWith("web:", StringComparison.Ordinal)).ToList())
        {
            if (_keptPages[key] is WebAppView web) web.SignOut();
            (_keptPages[key] as IDisposable)?.Dispose();
            _keptPages.Remove(key);
        }
    }
}
