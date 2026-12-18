using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SurveyX.Toolkit.NativePreview;

internal sealed class CompanionToolPane : UserControl, IDisposable
{
    private readonly CompanionLaunchPanel _launcher;
    public bool IsCold => _launcher.IsCold;
    public CompanionToolPane(Window owner, PreviewAccountHost account, string id, string title, UIElement packages)
    {
        _launcher = new(owner, account, id);
        var body = new StackPanel { Spacing = 14, Padding = new Thickness(22, 16, 22, 24), MaxWidth = 1440 };
        body.Children.Add(ToolPaneUi.Header(title, "Standalone companion · opens in a separate window"));
        body.Children.Add(ToolPaneUi.Card("Open installed application", _launcher,
            ToolPaneUi.Text(id == "folder-manager"
                ? "The existing Folder Manager uses its original shared settings and project index. Native Toolkit only checks for their presence; it never rewrites them or removes an old copy."
                : "Open the installed Auto Drafting application and continue drafting there. The preview does not load a hidden Flutter instance.")));
        body.Children.Add(ToolPaneUi.Card("Releases and downloads", packages));
        body.Children.Add(ToolPaneUi.Card("Help",
            new HyperlinkButton { Content = "SurveyX documentation", NavigateUri = new Uri("https://docs.surveyxdigital.com/") }));
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
    public void Dispose() => _launcher.Dispose();
}

internal static class ToolPaneUi
{
    internal static TextBlock Text(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap };
    internal static TextBlock Title(string value, double size = 18) => new() { Text = value, FontSize = size,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    internal static TextBlock Secondary(string value) => new() { Text = value,
        Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveySecondaryTextStyle"] };
    internal static StackPanel Header(string title, string description)
    {
        var result = Stack(Title(title, 28), Secondary(description));
        result.Spacing = 3;
        return result;
    }
    internal static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel { Spacing = 10 };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    internal static Border Card(string title, params UIElement[] children)
    {
        var body = Stack(Title(title));
        foreach (var child in children) body.Children.Add(child);
        return new Border { Child = body, Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyCardStyle"] };
    }
    internal static Button Button(string value, Action click)
    {
        var button = new Button { Content = value, HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyButtonStyle"] };
        button.Click += (_, _) => click();
        return button;
    }
}
