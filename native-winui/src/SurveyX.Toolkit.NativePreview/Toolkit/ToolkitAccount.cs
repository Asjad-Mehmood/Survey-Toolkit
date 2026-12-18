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

    private UIElement AccountPage()
    {
        var page = new StackPanel { Spacing = 18, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(Ui.Text("Account", 26, _t.Ink, FontWeights.Bold, family: Display));
        var c = _account.Controller;
        if (c is null)
        {
            page.Children.Add(Ui.Card(_t, Ui.Text(_sample ? "Signing in is switched off in this preview." : "The account can't be reached just now.", 13.5, _t.Muted, wrap: true)));
            return page;
        }
        var v = c.View;
        var card = new StackPanel { Spacing = 14 };
        card.Children.Add(Ui.Text("Your SurveyX Digital account", 17, _t.Ink, FontWeights.SemiBold));
        if (v is { State: SessionState.SignedIn, Identity: { } who })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            row.Children.Add(new Border
            {
                Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Background = B(WithAlpha(_t.Highlight, 0.12)),
                Child = new TextBlock { Text = who.Name.Length > 0 ? who.Name[..1].ToUpperInvariant() : "?", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = B(_t.Highlight), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(Ui.Text(who.Name, 16, _t.Ink, FontWeights.SemiBold));
            names.Children.Add(Ui.Text(who.Email, 13, _t.Muted));
            row.Children.Add(names);
            card.Children.Add(row);
            card.Children.Add(Ui.Text("Excel to KML, Traverse & Level, Slope Calculator and Auto Drafting open signed in to this account.", 13, _t.Muted, wrap: true));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(Ui.Outlined(_t, "My dashboard", "\uE8A7", (_, _) => WindowsToolHost.OpenInBrowser("https://www.surveyxdigital.com/dashboard")));
            buttons.Children.Add(Ui.Outlined(_t, "Sign out", "\uF3B1", (_, _) => _ = AccountAsync(async () => { await c.LogoutAsync(_life.Token); ClearWebApps(); return null; })));
            card.Children.Add(buttons);
        }
        else if (v.State == SessionState.VerificationRequired)
        {
            card.Children.Add(Ui.Text($"We sent a 6-digit code to {v.VerificationDestination}. Type it here to confirm your email. Not there? Look in Spam.", 13.5, _t.Ink, wrap: true));
            var code = Field("Code", "123456");
            card.Children.Add(code);
            card.Children.Add(Ui.Filled(_t, _accountBusy ? "Confirming…" : "Confirm", null, (_, _) => _ = AccountAsync(async () => Failure(await c.VerifyAsync(code.Text.Trim(), _life.Token))), enabled: !_accountBusy));
            var more = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            more.Children.Add(Ui.Outlined(_t, "Send a new code", null, (_, _) => _ = AccountAsync(async () => Failure(await c.ResendAsync(_life.Token)) ?? "A new code is on its way.")));
            more.Children.Add(Ui.Outlined(_t, "Back", null, (_, _) => _ = AccountAsync(async () => { await c.LogoutAsync(_life.Token); return null; })));
            card.Children.Add(more);
        }
        else if (v is { State: SessionState.DevicePending, Device: { } device })
        {
            card.Children.Add(Ui.Text("Your browser is open at surveyxdigital.com. Sign in there (Google works), then confirm this code:", 13.5, _t.Ink, wrap: true));
            var code = Ui.Text(device.Code, 28, _t.Ink, FontWeights.Bold, family: Mono);
            code.IsTextSelectionEnabled = true;
            card.Children.Add(new Border { Background = B(_t.CardSoft), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 12, 18, 12), HorizontalAlignment = HorizontalAlignment.Left, Child = code });
            var wait = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            wait.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16 });
            wait.Children.Add(Ui.Text("Waiting for the browser…", 13, _t.Muted));
            card.Children.Add(wait);
            var more = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            more.Children.Add(Ui.Outlined(_t, "Open the browser again", "\uE8A7", (_, _) => OpenDeviceUrl(device.Url)));
            more.Children.Add(Ui.Outlined(_t, "Cancel", null, (_, _) => { _devicePoll?.Cancel(); _ = AccountAsync(async () => { await c.LogoutAsync(_life.Token); return null; }); }));
            card.Children.Add(more);
        }
        else
        {
            // sign in or create an account
            var seg = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (id, label) in new[] { ("signin", "Sign in"), ("register", "Create an account") })
            {
                bool on = _accountStep == id;
                var b = new Button
                {
                    Content = Ui.Text(label, 13, on ? _t.OnAction : _t.Ink, on ? FontWeights.SemiBold : FontWeights.Normal),
                    Background = B(on ? _t.Action : _t.Card), BorderBrush = B(on ? _t.Action : _t.Line), BorderThickness = new Thickness(1),
                    Padding = new Thickness(18, 6, 18, 7), CornerRadius = id == "signin" ? new CornerRadius(999, 0, 0, 999) : new CornerRadius(0, 999, 999, 0),
                    Margin = new Thickness(id == "signin" ? 0 : -1, 0, 0, 0),
                };
                b.Click += (_, _) => { _accountStep = id; _accountInfo = ""; Render(); };
                seg.Children.Add(b);
            }
            card.Children.Add(seg);
            TextBox? name = null, company = null;
            if (_accountStep == "register") card.Children.Add(name = Field("Your name", ""));
            var email = Field("Email", "name@company.com");
            card.Children.Add(email);
            var password = new PasswordBox { Header = "Password", PlaceholderText = _accountStep == "register" ? "At least 8 characters" : "", CornerRadius = new CornerRadius(8) };
            card.Children.Add(password);
            if (_accountStep == "register") card.Children.Add(company = Field("Company (optional)", ""));
            card.Children.Add(Ui.Filled(_t, _accountBusy ? "Please wait…" : _accountStep == "signin" ? "Sign in" : "Create the account", null, (_, _) =>
            {
                string e = email.Text.Trim(), p = password.Password;
                _ = AccountAsync(async () =>
                {
                    if (e.Length == 0 || p.Length == 0) return "Type your email and password.";
                    var outcome = _accountStep == "signin"
                        ? await c.LoginAsync(e, p, _life.Token)
                        : await c.RegisterAsync(name!.Text.Trim(), e, p, string.IsNullOrWhiteSpace(company!.Text) ? null : company.Text.Trim(), _life.Token);
                    return outcome.Action == SessionAction.VerificationRequired ? null : Failure(outcome);
                });
            }, enabled: !_accountBusy));
            card.Children.Add(Ui.Outlined(_t, "Sign in with the browser (Google)", "\uE774", (_, _) => _ = StartDeviceAsync(c), enabled: !_accountBusy));
            var forgot = new HyperlinkButton { Content = "Forgot the password?", Padding = new Thickness(0) };
            forgot.Click += (_, _) => _ = AccountAsync(async () =>
            {
                if (email.Text.Trim().Length == 0) return "Type your email first.";
                await c.ForgotPasswordAsync(email.Text.Trim(), _life.Token);
                return "If that email has an account, a link to set a new password is on its way.";
            });
            card.Children.Add(forgot);
        }
        if (_accountInfo.Length > 0) card.Children.Add(Ui.Text(_accountInfo, 13, _t.Ink, wrap: true));
        page.Children.Add(Ui.Card(_t, card, padding: new Thickness(24)));
        page.Children.Add(Ui.Text("Your sign-in is kept on this PC, encrypted for your Windows account. Sign out removes it.", 12.5, _t.Muted, wrap: true));
        return page;
    }

    private TextBox Field(string header, string placeholder) => new() { Header = header, PlaceholderText = placeholder, CornerRadius = new CornerRadius(8) };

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
