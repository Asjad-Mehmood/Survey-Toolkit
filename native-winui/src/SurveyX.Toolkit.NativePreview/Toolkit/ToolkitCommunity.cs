using System.Text;
using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The SurveyX community, as in every program from SurveyX Digital (lib/src/support/community.dart):
/// Help → Community shows questions about the Toolkit from the website with Join; once per person, the first time
/// the Toolkit opens, the same window invites them to join. Nothing about the person is sent: the website only
/// counts that the window was shown or closed.</summary>
internal sealed partial class ToolkitWindow
{
    private const string Site = "www.surveyxdigital.com", CommunityIntroKey = "community-intro";
    private static readonly Color Navy = Hex(0x0B2A35), Gold = Hex(0xFFD100);
    private static readonly HttpClient s_http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private bool _dialogOpen;

    private sealed record Question(string Title, string Url, int Answers, bool Solved);
    private sealed record Feed(string Topic, IReadOnlyList<Question> Questions, string Join, string Browse);

    private static string CommunityUrl => $"https://{Site}/surveying-community/join?from=app-toolkit";

    /// <summary>Only website addresses are opened.</summary>
    private static string? SiteUrl(JsonElement e) =>
        e.ValueKind == JsonValueKind.String && Uri.TryCreate(e.GetString(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host == Site || u.Host.EndsWith(".surveyxdigital.com", StringComparison.Ordinal)) ? u.AbsoluteUri : null;

    /// <summary>The Toolkit's questions from the website; null when offline or switched off in the admin.</summary>
    private async Task<Feed?> LoadCommunityAsync()
    {
        if (_sample) return null;
        try
        {
            using var r = await s_http.GetAsync($"https://{Site}/api/community/app-feed?app=toolkit", _life.Token);
            if (!r.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(_life.Token));
            var j = doc.RootElement;
            if (j.ValueKind != JsonValueKind.Object || !j.TryGetProperty("enabled", out var on) || on.ValueKind != JsonValueKind.True) return null;
            if (!j.TryGetProperty("app", out var app) || !j.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Object) return null;
            string? join = links.TryGetProperty("join", out var jl) ? SiteUrl(jl) : null, browse = links.TryGetProperty("questions", out var bl) ? SiteUrl(bl) : null;
            if (join is null || browse is null) return null;
            var questions = new List<Question>();
            if (j.TryGetProperty("questions", out var qs) && qs.ValueKind == JsonValueKind.Array)
                foreach (var q in qs.EnumerateArray().Take(3))
                {
                    if (q.ValueKind != JsonValueKind.Object || !q.TryGetProperty("url", out var qu) || SiteUrl(qu) is not { } url) continue;
                    if (!q.TryGetProperty("title", out var title) || title.ValueKind != JsonValueKind.String) continue;
                    int answers = q.TryGetProperty("answers", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetInt32(out int n) ? n : 0;
                    bool solved = q.TryGetProperty("solved", out var s) && s.ValueKind == JsonValueKind.True;
                    questions.Add(new Question(title.GetString()!, url, answers, solved));
                }
            if (j.TryGetProperty("stats", out var st) && st.ValueKind == JsonValueKind.Object && st.TryGetProperty("members", out var m) && m.TryGetInt32(out int members)) _communityMembers = members;
            string topic = app.ValueKind == JsonValueKind.Object && app.TryGetProperty("topicName", out var tn) && tn.ValueKind == JsonValueKind.String ? tn.GetString()! : "Survey Toolkit";
            return new Feed(topic, questions, join, browse);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Counts for Admin → Community → Join prompts → Inside the apps; no personal data.</summary>
    private void CountPrompt(string what)
    {
        if (_sample) return;
        _ = Task.Run(async () =>
        {
            try
            {
                using var body = new StringContent(JsonSerializer.Serialize(new { prompt = "app", @event = what }), Encoding.UTF8, "text/plain");
                using var _ = await s_http.PostAsync($"https://{Site}/api/growth/prompts", body);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
        });
    }

    /// <summary>A box over the window with the Toolkit's look (white, 10 px corners, no grey footer).</summary>
    private ContentDialog Box(UIElement content, double width, Thickness padding)
    {
        var d = new ContentDialog
        {
            XamlRoot = _root.XamlRoot, Content = content, RequestedTheme = _t.ElementTheme,
            Background = B(_t.Card), BorderBrush = B(_t.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = padding, FullSizeDesired = false,
        };
        d.Resources["ContentDialogMinWidth"] = width;
        d.Resources["ContentDialogMaxWidth"] = width;
        d.Resources["ContentDialogPadding"] = padding;
        d.Resources["ContentDialogTopOverlay"] = B(_t.Card);
        d.Resources["ContentDialogBackground"] = B(_t.Card);
        return d;
    }

    private async Task ShowBoxAsync(ContentDialog d)
    {
        if (_dialogOpen || _root.XamlRoot is null) return;
        _dialogOpen = true;
        try { await d.ShowAsync(); }
        catch (Exception) { }
        finally { _dialogOpen = false; }
    }

    /// <summary>The community window: Help → Community, or the one-time invitation (<paramref name="intro"/>).</summary>
    private async Task ShowCommunityAsync(bool intro)
    {
        if (_dialogOpen || _root.XamlRoot is null) return;
        var body = new StackPanel();
        var head = new StackPanel { Padding = new Thickness(20, 20, 20, 18), Background = B(Navy), BorderBrush = B(Gold), BorderThickness = new Thickness(0, 0, 0, 3) };
        var label = Ui.Text(intro ? "NEW IN SURVEY TOOLKIT" : "SURVEYX COMMUNITY", 11, Gold, FontWeights.SemiBold);
        label.CharacterSpacing = 130;
        head.Children.Add(label);
        var title = Ui.Text(intro ? "Join the SurveyX community" : "Surveyors helping surveyors", 17, Microsoft.UI.Colors.White, FontWeights.Bold);
        title.Margin = new Thickness(0, 6, 0, 0);
        head.Children.Add(title);
        var sub = Ui.Text("Ask, answer and share with working surveyors.", 13, WithAlpha(Microsoft.UI.Colors.White, 0.78), wrap: true);
        sub.Margin = new Thickness(0, 6, 0, 0);
        head.Children.Add(sub);
        body.Children.Add(head);
        var loading = new ProgressBar { IsIndeterminate = true, Height = 2, MinHeight = 2, Foreground = B(_t.Action), Background = B(Microsoft.UI.Colors.Transparent) };
        body.Children.Add(loading);
        var middle = new StackPanel { Padding = new Thickness(20, 16, 20, 4) };
        body.Children.Add(middle);
        var foot = new StackPanel { Padding = new Thickness(20, 8, 20, 16), Spacing = 8 };
        var join = Ui.Filled(_t, intro ? "Join the community" : "Open the community", null, null, enabled: false);
        join.Resources["ButtonBackground"] = B(Gold);
        join.Resources["ButtonBackgroundPointerOver"] = B(Lerp(Gold, Microsoft.UI.Colors.White, 0.15));
        join.Resources["ButtonBackgroundPressed"] = B(Gold);
        join.Background = B(Gold);
        ((TextBlock)((StackPanel)join.Content).Children[^1]).Foreground = B(Hex(0x171802));
        foot.Children.Add(Wide(join));
        var browse = Ui.Outlined(_t, "Browse questions", null, null);
        browse.Visibility = Visibility.Collapsed;
        foot.Children.Add(Wide(browse));
        var close = Ui.Quiet(_t, intro ? "Not now" : "Close");
        close.HorizontalAlignment = HorizontalAlignment.Right;
        foot.Children.Add(close);
        body.Children.Add(foot);

        var d = Box(new ScrollViewer { Content = body }, 460, new Thickness(0));
        string joinUrl = CommunityUrl;
        join.Click += (_, _) => { d.Hide(); WindowsToolHost.OpenInBrowser(joinUrl); };
        close.Click += (_, _) => { if (intro) CountPrompt("closed"); d.Hide(); };
        d.Opened += async (_, _) =>
        {
            var feed = await LoadCommunityAsync();
            loading.Visibility = Visibility.Collapsed;
            if (feed is { Questions.Count: > 0 })
            {
                var topic = Ui.Text($"{feed.Topic.ToUpperInvariant()} QUESTIONS", 11, _t.Muted, FontWeights.SemiBold);
                topic.CharacterSpacing = 100;
                topic.Margin = new Thickness(0, 0, 0, 8);
                middle.Children.Add(topic);
                foreach (var q in feed.Questions)
                {
                    var qb = new StackPanel { Spacing = 4 };
                    qb.Children.Add(Ui.Text(q.Title, 13, _t.Ink, FontWeights.SemiBold, wrap: true));
                    qb.Children.Add(Ui.Text($"{(q.Solved ? "✓ Solved · " : "")}{q.Answers} {(q.Answers == 1 ? "answer" : "answers")}", 12,
                        q.Solved ? (_t.Dark ? Hex(0x34D399) : Hex(0x047857)) : _t.Muted));
                    var b = new Button
                    {
                        Content = qb, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Background = B(_t.Card), BorderBrush = B(_t.Line), BorderThickness = new Thickness(1),
                        Margin = new Thickness(0, 0, 0, 8),
                    };
                    b.Resources["ButtonBackgroundPointerOver"] = B(Blend(_t.Card, _t.Ink, 0.04));
                    string url = q.Url;
                    b.Click += (_, _) => { d.Hide(); WindowsToolHost.OpenInBrowser(url); };
                    middle.Children.Add(b);
                }
            }
            foreach (var line in new[]
            {
                "Ask about Survey Toolkit, field methods or CAD, and get answers from working surveyors",
                "Share your LISP routines, templates and resources",
                "Free: one SurveyX account for the website, programs and community",
            })
            {
                var row = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = B(Gold), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) });
                var tb = Ui.Text(line, 12, _t.Muted, wrap: true);
                Grid.SetColumn(tb, 1);
                row.Children.Add(tb);
                middle.Children.Add(row);
            }
            if (feed is not null)
            {
                joinUrl = feed.Join;
                if (!intro)
                {
                    ((TextBlock)((StackPanel)join.Content).Children[^1]).Text = "Join free";
                    ((TextBlock)((StackPanel)browse.Content).Children[^1]).Text = $"Browse {feed.Topic} questions";
                    browse.Visibility = Visibility.Visible;
                    string b = feed.Browse;
                    browse.Click += (_, _) => { d.Hide(); WindowsToolHost.OpenInBrowser(b); };
                }
            }
            join.IsEnabled = true;
        };
        await ShowBoxAsync(d);
    }

    /// <summary>Once per person: twenty seconds in, never over another window, the invitation to join.</summary>
    private async Task CommunityIntroAsync()
    {
        if (_store.Read(CommunityIntroKey) is not null) return;
        for (int i = 0; i < 20; i++)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(20), _life.Token); }
            catch (OperationCanceledException) { return; }
            if (_dialogOpen || NeedsSignIn || _main is null) continue;
            _store.Write(CommunityIntroKey, "shown");
            CountPrompt("shown");
            await ShowCommunityAsync(intro: true);
            return;
        }
    }
}
