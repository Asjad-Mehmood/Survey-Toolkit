using Microsoft.UI.Xaml;
using System.Threading;

namespace SurveyX.Toolkit.NativePreview;

public partial class App : global::Microsoft.UI.Xaml.Application
{
    internal const string PreviewMutex = @"Local\SurveyX.Toolkit.NativePreview";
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
            PreviewBootDiagnostics.Mark("App.MainWindow:start");
            _window = new MainWindow();
            PreviewBootDiagnostics.Mark("App.MainWindow:created");
            // Keep the single-instance lease for the process lifetime. Closing a window may
            // still leave a cooperative worker finishing a SQLite transaction. The OS releases
            // the handle on process exit, before another preview may recover interrupted jobs.
            _window.Activate();
            PreviewBootDiagnostics.Mark("App.MainWindow:activated");
        }
        catch (Exception ex)
        {
            PreviewBootDiagnostics.Mark("App.OnLaunched:failure", ex);
            _instance?.ReleaseMutex();
            _instance?.Dispose();
            _instance = null;
            throw;
        }
    }
}
