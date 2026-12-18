using Microsoft.UI.Xaml;
using Microsoft.Web.WebView2.Core;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>One private browser profile per workspace identity/generation, shared by at most three tools.
/// A new account or local sign-out never reuses the prior generation's browser cookies.</summary>
internal sealed class WebWorkspaceSession : IDisposable
{
    private readonly PreviewAccountHost _account;
    private readonly DispatcherTimer _identityWatch = new() { Interval = TimeSpan.FromSeconds(2) };
    private Task<CoreWebView2Environment>? _environment;
    private bool _bound;
    private string? _identity;
    private string _profile = NewProfile();
    public int Generation { get; private set; }
    public string? LastTool { get; private set; }
    private static string RecallPath => Path.Combine(PreviewPaths.Root, "Data", "last-web-workspace.txt");
    public event Action? Invalidated;

    public WebWorkspaceSession(PreviewAccountHost account)
    {
        _account = account;
        _identityWatch.Tick += WatchIdentity;
        if (!PreviewBootDiagnostics.Enabled)
        {
            try
            {
                if (PreviewUiPreferences.SafePath(RecallPath) && File.Exists(RecallPath))
                {
                    using var stream = new FileStream(RecallPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (stream.Length is > 0 and <= 32)
                    {
                        using var reader = new StreamReader(stream);
                        string id = reader.ReadToEnd();
                        if (WebWorkspacePolicy.PathFor(id) is not null) LastTool = id;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
    }

    public void RememberTool(string id)
    {
        if (PreviewBootDiagnostics.Enabled || WebWorkspacePolicy.PathFor(id) is null || LastTool == id) return;
        LastTool = id;
        string? temporary = null;
        try
        {
            if (!PreviewUiPreferences.SafePath(RecallPath)) return;
            string folder = Path.GetDirectoryName(RecallPath)!;
            Directory.CreateDirectory(folder);
            if (!PreviewUiPreferences.SafePath(RecallPath)) return;
            temporary = Path.Combine(folder, ".web-recall-" + Guid.NewGuid().ToString("N"));
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            { writer.Write(id); writer.Flush(); stream.Flush(flushToDisk: true); }
            if (!PreviewUiPreferences.SafePath(RecallPath)) return;
            File.Move(temporary, RecallPath, overwrite: true);
            temporary = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        finally
        {
            try { if (temporary is not null && PreviewUiPreferences.SafePath(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
    }

    private static string NewProfile() => "workspace" + Guid.NewGuid().ToString("N");

    public bool TryBind(string? identity)
    {
        if (_bound) return string.Equals(identity, _identity, StringComparison.Ordinal);
        _bound = true;
        _identity = identity;
        if (identity is not null) _identityWatch.Start();
        return true;
    }

    private void WatchIdentity(object? sender, object e)
    {
        if (_identity is not null && _account.Controller?.View.Identity?.Id != _identity)
            Invalidated?.Invoke();
    }

    public async Task<(CoreWebView2Environment Environment, CoreWebView2ControllerOptions Options)> GetOptionsAsync(int generation)
    {
        if (PreviewBootDiagnostics.Enabled || generation != Generation) throw new OperationCanceledException();
        string folder = Path.Combine(PreviewPaths.Root, "Data", "WebWorkspaceProfiles");
        if (!PreviewUiPreferences.SafePath(folder)) throw new IOException("Unsafe browser profile path.");
        Directory.CreateDirectory(folder);
        if (!PreviewUiPreferences.SafePath(folder)) throw new IOException("Unsafe browser profile path.");
        // Reuse one environment; creation is lazy and only on explicit navigation.
        _environment ??= CreateAsync(folder);
        CoreWebView2Environment environment;
        try { environment = await _environment; }
        catch { _environment = null; throw; }
        if (generation != Generation) throw new OperationCanceledException();
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = _profile;
        options.IsInPrivateModeEnabled = true;
        return (environment, options);
    }

    private static async Task<CoreWebView2Environment> CreateAsync(string folder) =>
        await CoreWebView2Environment.CreateWithOptionsAsync(null, folder, new CoreWebView2EnvironmentOptions());

    public void Reset()
    {
        Generation++;
        _bound = false;
        _identity = null;
        _profile = NewProfile();
        _identityWatch.Stop();
    }

    public void Dispose()
    {
        Reset();
        _identityWatch.Tick -= WatchIdentity;
        _environment = null;
    }
}
