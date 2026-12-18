using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class DiagnosticsPane : UserControl, IDisposable
{
    private readonly PreviewTray _tray = new();
    private WebView2? _browser;
    private bool _closed;
    private readonly Window? _owner;

    public DiagnosticsPane(Window owner) : this() => _owner = owner;

    public DiagnosticsPane()
    {
        InitializeComponent();
        ShowEnvironment();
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
