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
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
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
            _window = new MainWindow();
            _window.Closed += (_, _) =>
            {
                _instance?.ReleaseMutex();
                _instance?.Dispose();
                _instance = null;
            };
            _window.Activate();
        }
        catch
        {
            _instance?.ReleaseMutex();
            _instance?.Dispose();
            _instance = null;
            throw;
        }
    }
}
