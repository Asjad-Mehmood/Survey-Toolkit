using Microsoft.UI.Xaml;
using System.Threading;
using System.Runtime.InteropServices;
using WinRT.Interop;

namespace SurveyX.Toolkit.NativePreview;

public partial class App : global::Microsoft.UI.Xaml.Application
{
    internal const string PreviewMutex = @"Local\SurveyX.Toolkit.NativePreview";
    private const string ActivationEvent = @"Local\SurveyX.Toolkit.NativePreview.Activate";
    private EventWaitHandle? _activation;
    private RegisteredWaitHandle? _activationRegistration;
    private Window? _window;
    private Mutex? _instance;

    public App()
    {
        PreviewBootDiagnostics.Mark("App.InitializeComponent:start");
        try
        {
            InitializeComponent();
            PreviewBootDiagnostics.Mark("App.InitializeComponent:done");
            UnhandledException += (_, args) => PreviewBootDiagnostics.Mark("App.UnhandledException", args.Exception);
        }
        catch (Exception ex)
        {
            PreviewBootDiagnostics.Mark("App.InitializeComponent:failure", ex);
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        PreviewBootDiagnostics.Mark("App.OnLaunched:start");
        _instance = new Mutex(true, PreviewMutex, out var firstInstance);
        if (!firstInstance)
        {
            // An installer can own the same mutex but will not create the activation event.
            // Never start a second workspace or force a running process to close.
            try
            {
                using var existing = EventWaitHandle.OpenExisting(ActivationEvent);
                existing.Set();
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException) { }
            _instance.Dispose();
            _instance = null;
            Exit();
            return;
        }

        try
        {
            if (PreviewBootDiagnostics.Enabled)
            {
                if (!WindowsSessionVault.RunSyntheticProbe())
                {
                    PreviewBootDiagnostics.Mark("CI.SessionVault:failed");
                    throw new InvalidOperationException("Synthetic credential-vault probe failed.");
                }
                PreviewBootDiagnostics.Mark("CI.SessionVault:passed");
                if (!PreviewLocalStorageProbe.Run())
                {
                    PreviewBootDiagnostics.Mark("CI.LocalStorage:failed");
                    throw new InvalidOperationException("Synthetic local-storage probe failed.");
                }
                PreviewBootDiagnostics.Mark("CI.LocalStorage:passed");
            }
            _activation = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEvent);
            PreviewBootDiagnostics.Mark("App.MainWindow:start");
            // the Survey Toolkit window (Toolkit/ToolkitWindow.cs); MainWindow is the earlier preview shell
            _window = new Toolkit.ToolkitWindow();
            PreviewBootDiagnostics.Mark("App.MainWindow:created");
            // Keep the single-instance lease for the process lifetime. Closing a window may
            // still leave a cooperative worker finishing a SQLite transaction. The OS releases
            // the handle on process exit, before another preview may recover interrupted jobs.
            _window.Activate();
            var dispatcher = _window.DispatcherQueue;
            _activationRegistration = ThreadPool.RegisterWaitForSingleObject(_activation,
                (_, _) => dispatcher.TryEnqueue(ActivateExistingWindow), null, Timeout.Infinite, executeOnlyOnce: false);
            _window.Closed += (_, _) => StopActivation();
            PreviewBootDiagnostics.Mark("App.MainWindow:activated");
        }
        catch (Exception ex)
        {
            PreviewBootDiagnostics.Mark("App.OnLaunched:failure", ex);
            StopActivation();
            _instance?.ReleaseMutex();
            _instance?.Dispose();
            _instance = null;
            throw;
        }
    }
    private void ActivateExistingWindow()
    {
        if (_window is not { } window) return;
        var handle = WindowNative.GetWindowHandle(window);
        if (IsIconic(handle)) _ = ShowWindow(handle, 9); // SW_RESTORE
        window.Activate();
        _ = SetForegroundWindow(handle); // Windows may decline foreground focus.
    }

    private void StopActivation()
    {
        _window = null;
        _activationRegistration?.Unregister(null);
        _activationRegistration = null;
        _activation?.Dispose();
        _activation = null;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);
}
