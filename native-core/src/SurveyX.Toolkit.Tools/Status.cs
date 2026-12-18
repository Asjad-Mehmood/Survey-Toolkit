namespace SurveyX.Toolkit.Tools;

/// <summary>What a tool's card says (lib/src/toolkit/status.dart).</summary>
public enum ToolState
{
    /// <summary>Still looking on this PC.</summary>
    Checking,
    /// <summary>Installed, but the latest version can't be read just now.</summary>
    Unknown,
    NotInstalled,
    UpToDate,
    UpdateAvailable,
    /// <summary>RoadPro on a PC without AutoCAD.</summary>
    NeedsAutocad,
}

public static class ToolStatus
{
    public static ToolState StateOf(FeedTool tool, Installed? installed, bool autocad = true)
    {
        if (installed is null) return ToolState.Checking;
        if (!installed.Found)
            return tool.Install.Kind == "autocad-bundle" && !autocad ? ToolState.NeedsAutocad : ToolState.NotInstalled;
        if (tool.Version is null) return ToolState.Unknown;
        return Versions.IsNewer(tool.Version, installed.Version!) ? ToolState.UpdateAvailable : ToolState.UpToDate;
    }

    public static string Label(this ToolState s) => s switch
    {
        ToolState.Checking => "Checking",
        ToolState.Unknown => "Installed",
        ToolState.NotInstalled => "Not installed",
        ToolState.UpToDate => "Up to date",
        ToolState.UpdateAvailable => "Update available",
        ToolState.NeedsAutocad => "Needs AutoCAD",
        _ => "",
    };
}
