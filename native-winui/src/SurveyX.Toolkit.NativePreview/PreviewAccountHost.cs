using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Lazy explicit live account connection. Startup and CI never create the
/// transport or read the actual vault. The host, not a tab, owns the session.</summary>
internal sealed class PreviewAccountHost : IDisposable
{
    private WebsiteTransport? _transport;
    public AccountSessionController? Controller { get; private set; }
    internal event Action? WebSessionsEnding;
    internal void ClearWebSessions() => WebSessionsEnding?.Invoke();

    public bool Enable()
    {
        if (PreviewBootDiagnostics.Enabled) return false;
        if (Controller is not null) return true;
        _transport = WebsiteTransport.CreateProduction(PreviewBuild.Version);
        Controller = new AccountSessionController(new WebsiteAccountGateway(_transport),
            TimeProvider.System, new WindowsSessionVault());
        return true;
    }

    public void Dispose()
    {
        _transport?.Dispose();
        _transport = null;
        Controller = null;
    }
}
