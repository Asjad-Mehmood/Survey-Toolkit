namespace SurveyX.Toolkit.NativePreview;

/// <summary>All writable preview state must remain under the distinct preview root.</summary>
internal static class PreviewPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SurveyX Digital", "Toolkit Native Preview");

    public static string BrowserProfile => Path.Combine(Root, "Data", "WebView2");
}
