using System.Collections.Immutable;
using SurveyX.Toolkit.Application;

namespace SurveyX.Toolkit.Presentation;

public sealed record WorkspaceRoute(string Id, string Title, string SearchTerms, string Description);

/// <summary>Only known built-in routes may open. No file path, URL, or executable interpretation.</summary>
public static class WorkspaceRoutes
{
    public const string Home = "home";
    public const string Workspace = "workspace";
    public const string Tools = "tools";
    public const string Engineering = "engineering";
    public const string Jobs = "jobs";
    public const string Account = "account";
    public const string Settings = "settings";
    public const string Help = "help";
    public const string Diagnostics = "diagnostics";

    public static ImmutableArray<WorkspaceRoute> All { get; } =
        [
            new(Home, "Home", "dashboard start", "Quick actions and tool status"),
            new(Workspace, "Workspace", "projects points sample", "Survey data and project workspace"),
            new(Tools, "Tools", "catalog applications software", "Browse surveying tools"),
            new(Engineering, "Engineering", "native projects points CSV Excel KML GIS DXF coordinate conversion UTM traverse level slope road terrain cut fill", "Local engineering workspace and calculations"),
            new(Jobs, "Jobs", "progress cancel calculations", "Background calculation status"),
            new(Account, "Account", "login sign in register verification browser password session", "SurveyX account and remembered session"),
            new(Settings, "Settings", "theme appearance preferences", "Appearance and navigation"),
            new(Help, "Help", "documentation support guides shortcuts", "Documentation and keyboard shortcuts"),
            new(Diagnostics, "Diagnostics", "webview runtime file picker tray", "Windows compatibility checks"),
            .. ModuleCatalog.BuiltIn.Select(m => new WorkspaceRoute(m.EntryRoute, m.DisplayName, m.Id,
                "Tool workspace"))
        ];

    public static WorkspaceRoute? Find(string? id) =>
        All.FirstOrDefault(route => string.Equals(route.Id, id, StringComparison.Ordinal));

    public static ImmutableArray<WorkspaceRoute> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var terms = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length > 12 || query.Length > 256) return [];
        return All.Where(route => terms.All(term =>
            (route.Title + " " + route.SearchTerms + " " + route.Description)
                .Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(route => route.Title.StartsWith(query.Trim(), StringComparison.OrdinalIgnoreCase))
            .ThenBy(route => route.Title, StringComparer.OrdinalIgnoreCase).ToImmutableArray();
    }
}

/// <summary>Bounded UI-only open-tab and navigation history. Home is permanent.
/// Reopening a route reuses its tab. Closed routes are removed from history.</summary>
public sealed class WorkspaceNavigation
{
    private readonly List<string> _open = [WorkspaceRoutes.Home];
    private readonly List<string> _history = [WorkspaceRoutes.Home];
    private readonly int _capacity;
    private int _index;

    public WorkspaceNavigation(int capacity = 8)
    {
        if (capacity is < 2 or > 16) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    public ImmutableArray<string> OpenTabs => [.. _open];
    public string Active => _history[_index];
    public bool CanGoBack => _index > 0;
    public bool CanGoForward => _index < _history.Count - 1;

    public bool Open(string route)
    {
        if (WorkspaceRoutes.Find(route) is null) return false;
        if (!_open.Contains(route))
        {
            if (_open.Count >= _capacity) return false;
            _open.Add(route);
        }
        if (Active == route) return true;
        _history.RemoveRange(_index + 1, _history.Count - _index - 1);
        _history.Add(route);
        if (_history.Count > 32) _history.RemoveAt(0);
        _index = _history.Count - 1;
        return true;
    }

    public bool Back()
    {
        if (!CanGoBack) return false;
        _index--;
        return true;
    }

    public bool Forward()
    {
        if (!CanGoForward) return false;
        _index++;
        return true;
    }

    public bool Close(string route)
    {
        if (route == WorkspaceRoutes.Home || !_open.Remove(route)) return false;
        var oldActive = Active;
        int newIndex = _history.Take(_index + 1).Count(id => id != route) - 1;
        _history.RemoveAll(id => id == route);
        if (_history.Count == 0) _history.Add(WorkspaceRoutes.Home);
        _index = Math.Clamp(newIndex, 0, _history.Count - 1);
        // Preserve current selection when a different tab was closed.
        if (oldActive != route && Active != oldActive)
            Open(oldActive);
        return true;
    }
}
