using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class DiagnosticsPane : UserControl, IDisposable
{
    private readonly TextBlock EnvironmentStatus = Status("");
    private readonly TextBlock FileStatus = Status("No file selected");
    private readonly TextBlock BrowserStatus = Status("Not initialized");
    private readonly TextBlock TrayStatus = Status("Not active");
    private readonly Grid BrowserHost = new();
    private readonly Button BrowserButton;
    private readonly PreviewTray _tray = new();
    private WebView2? _browser;
    private bool _closed;
    private readonly Window? _owner;

    public DiagnosticsPane(Window owner) : this() => _owner = owner;

    public DiagnosticsPane()
    {
        BrowserButton = Command("Initialize WebView2 test", InitializeBrowser_Click);
        var stack = new StackPanel { MaxWidth = 1440, Spacing = 14, Padding = new Thickness(22, 16, 22, 24) };
        stack.Children.Add(Panel(Heading("Diagnostics", 28),
            Description("Isolated Windows compatibility checks. No account, installation or production settings are accessed.")));
        stack.Children.Add(Card("Environment", EnvironmentStatus, Command("Check environment", CheckEnvironment_Click)));
        stack.Children.Add(Card("Native file picker", Description("Choose a synthetic CSV. Only its file name is displayed."),
            Command("Choose a CSV", PickFile_Click), FileStatus));
        stack.Children.Add(Card("Embedded browser compatibility",
            Description("Loads an offline sample using a separate preview profile. No account or external website is loaded."),
            BrowserButton, BrowserStatus, BrowserHost));
        stack.Children.Add(Card("Windows notification area",
            Description("Create a temporary preview tray icon and request a test notification. The icon is removed on exit."),
            Command("Test tray notification", TestTray_Click), Command("Remove preview icon", RemoveTray_Click), TrayStatus));
        Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        ShowEnvironment();
    }

    private static StackPanel Panel(params UIElement[] children)
    {
        var panel = new StackPanel { Spacing = 10 };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    private static Border Card(string title, params UIElement[] children)
    {
        var panel = Panel(Heading(title, 18));
        foreach (var child in children) panel.Children.Add(child);
        return new Border
        {
            Child = panel,
            Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyCardStyle"]
        };
    }

    private static TextBlock Heading(string text, double size) => new()
    {
        Text = text, FontSize = size, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
    };

    private static TextBlock Description(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static TextBlock Status(string text)
    {
        var block = Description(text);
        AutomationProperties.SetLiveSetting(block, AutomationLiveSetting.Polite);
        return block;
    }

    private static Button Command(string label, RoutedEventHandler handler)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyButtonStyle"] };
        button.Click += handler;
        return button;
    }

    private void ShowEnvironment()
    {
        var framework = RuntimeInformation.FrameworkDescription;
        EnvironmentStatus.Text = $"{framework}\nArchitecture: {RuntimeInformation.ProcessArchitecture}\nWindows: {Environment.OSVersion.Version}\nIsolated native preview";
    }

    private void CheckEnvironment_Click(object sender, RoutedEventArgs e) => ShowEnvironment();

    private async void PickFile_Click(object sender, RoutedEventArgs e)
    {
        if (_owner is null) return;
        if (sender is Button button) button.IsEnabled = false;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".csv");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_owner));
            var file = await picker.PickSingleFileAsync();
            if (!_closed) FileStatus.Text = file is null ? "Selection cancelled" : $"Selected: {file.Name}";
        }
        catch (Exception ex)
        {
            if (!_closed) FileStatus.Text = $"Picker unavailable ({ex.GetType().Name}).";
        }
        finally
        {
            if (!_closed && sender is Button source) source.IsEnabled = true;
        }
    }

    private async void InitializeBrowser_Click(object sender, RoutedEventArgs e)
    {
        BrowserButton.IsEnabled = false;
        BrowserStatus.Text = "Initializing isolated WebView2...";
        WebView2? browser = null;
        try
        {
            Directory.CreateDirectory(PreviewPaths.BrowserProfile);
            browser = new WebView2 { Height = 180 };
            _browser = browser;
            BrowserHost.Children.Add(browser);
            var env = await CoreWebView2Environment.CreateWithOptionsAsync(null, PreviewPaths.BrowserProfile, new CoreWebView2EnvironmentOptions());
            if (_closed) return;
            await browser.EnsureCoreWebView2Async(env);
            if (_closed) return;
            var core = browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsScriptEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.NavigationStarting += (_, args) =>
            {
                if (args.Uri != "about:blank") args.Cancel = true;
            };
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.NavigationCompleted += (_, args) =>
            {
                if (!_closed)
                    BrowserStatus.Text = args.IsSuccess
                        ? $"Offline sample loaded · WebView2 {env.BrowserVersionString}"
                        : $"Navigation failed ({args.WebErrorStatus}).";
            };
            core.NavigateToString("""
                <!doctype html><html lang="en"><meta charset="utf-8">
                <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline';">
                <style>body{background:#F3F7FA;color:#19334D;font:16px Segoe UI,sans-serif;padding:20px}h2{font-size:20px}</style>
                <h2>SurveyX offline test</h2><p>WebView2 is displaying local HTML.</p></html>
                """);
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                BrowserStatus.Text = $"WebView2 unavailable ({ex.GetType().Name}). Install or repair the official WebView2 runtime and retry.";
                if (browser is not null)
                {
                    BrowserHost.Children.Remove(browser);
                    browser.Close();
                }
                _browser = null;
                BrowserButton.IsEnabled = true;
            }
        }
    }

    private void TestTray_Click(object sender, RoutedEventArgs e)
    {
        if (_owner is null) return;
        TrayStatus.Text = _tray.Show(WindowNative.GetWindowHandle(_owner))
            ? "Preview tray icon added. Notification requested; Windows may suppress it."
            : "Windows did not accept the preview tray icon.";
    }

    private void RemoveTray_Click(object sender, RoutedEventArgs e) =>
        TrayStatus.Text = _tray.Remove() ? "Preview icon removed." : "Windows could not remove the preview icon.";

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _tray.Dispose();
        _browser?.Close();
        _browser = null;
    }
}
