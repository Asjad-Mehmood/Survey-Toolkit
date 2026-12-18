using System.Text.Json.Nodes;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using SurveyX.Toolkit.Tools;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The tools page's website calls through the reviewed website transport: the tool feed (no sign-in
/// needed) and a one-use sign-in code for a program when an account is signed in.</summary>
internal sealed class ToolkitWebsiteApi(IWebsiteTransport transport, Func<SurveyX.Toolkit.Application.AccountSessionController?> account) : IToolkitApi
{
    public bool IsTester => false; // the reviewed transport doesn't send device reports yet

    public async Task<JsonNode?> GetFeedAsync(CancellationToken token)
    {
        var reply = await transport.SendAsync(WebsiteOperation.Feed, null, null, token).ConfigureAwait(false);
        if (reply.Failure is not null || reply.StatusCode is null)
            throw new ToolkitApiException("No connection to surveyxdigital.com.");
        if (reply.StatusCode is not 200)
            throw new ToolkitApiException($"surveyxdigital.com answered {reply.StatusCode}. Showing what was known at the last check.", reply.StatusCode);
        try { return JsonNode.Parse(reply.Json.Span); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    public Task ReportAsync(JsonObject body, CancellationToken token) => Task.CompletedTask;

    public async Task<string?> AppCodeAsync(string toolId, CancellationToken token)
    {
        if (account() is not { } controller || controller.View.State != SurveyX.Toolkit.Application.SessionState.SignedIn) return null;
        return await controller.RequestAppCodeAsync(toolId, token).ConfigureAwait(false) is ProtocolResult<AppSignInCode>.Success s ? s.Value.Code : null;
    }
}

/// <summary>The CI screenshot mode: a fixed tool list and a pretend PC, no network and nothing installed.</summary>
internal sealed class SampleToolkit : IToolkitApi, IDetector
{
    public bool IsTester => false;
    public Task<JsonNode?> GetFeedAsync(CancellationToken token) => Task.FromResult(JsonNode.Parse(Feed));
    public Task ReportAsync(JsonObject body, CancellationToken token) => Task.CompletedTask;
    public Task<string?> AppCodeAsync(string toolId, CancellationToken token) => Task.FromResult<string?>(null);
    public Task<bool> HasAutocadAsync() => Task.FromResult(true);
    public Task<Installed> FindAsync(FeedTool tool) => Task.FromResult(tool.Id switch
    {
        "excel-to-kml" => new Installed("4.3.1", @"C:\Program Files\Excel to KML", @"C:\Program Files\Excel to KML\ExcelToKML.exe"),
        "slope" => new Installed("1.5.0", @"C:\Program Files\Slope Calculator", @"C:\Program Files\Slope Calculator\SlopeCalculator.exe"),
        _ => Installed.None,
    });

    private const string Sha = "0000000000000000000000000000000000000000000000000000000000000000";
    private static string Tool(string id, string name, string platform, string page, string version, string install, string? web = null) =>
        $$"""{"id":"{{id}}","name":"{{name}}","platform":"{{platform}}","page":"{{page}}","version":"{{version}}"{{(web is null ? "" : $",\"webApp\":\"{web}\"")}},"download":{"url":"https://www.surveyxdigital.com/download/{{id}}.exe","file":"{{id}}.exe","sha256":"{{Sha}}"},"install":{{install}}}""";

    private static readonly string Feed = "{\"schema\":1,\"tools\":[" + string.Join(",",
        Tool("excel-to-kml", "Excel to KML", "Windows", "https://www.surveyxdigital.com/features", "4.7.0", """{"kind":"installer","registryKey":"ExcelToKMLPro","exe":["ExcelToKML.exe"],"quietArgs":["/S","/NOLAUNCH"]}"""),
        Tool("roadpro", "RoadPro", "AutoCAD plugin", "https://www.surveyxdigital.com/roadpro", "3.7.1", """{"kind":"autocad-bundle","files":["RoadPro.lsp"],"main":"RoadPro.lsp","needs":"Full AutoCAD, Civil 3D or Map 3D 2014 or newer (not AutoCAD LT)"}"""),
        Tool("traverse", "Traverse & Level", "Web app and Windows", "https://www.surveyxdigital.com/traverse", "2.5.1", """{"kind":"installer","registryKey":"TraversePro","exe":["TraverseLevel.exe"]}""", "https://www.surveyxdigital.com/traverse/app"),
        Tool("folder-manager", "Project Folder Manager", "Windows", "https://www.surveyxdigital.com/project-folder-manager", "7.3.2", """{"kind":"installer","registryKey":"ProjectFolderManager","exe":["ProjectFolderManager.exe"]}"""),
        Tool("slope", "Slope Calculator", "Web app and Windows", "https://www.surveyxdigital.com/slope-calculation", "1.5.0", """{"kind":"installer","registryKey":"SlopeCalculator","exe":["SlopeCalculator.exe"]}""", "https://www.surveyxdigital.com/slope-calculation/app"),
        Tool("auto-draft", "Auto Drafting", "Windows", "https://www.surveyxdigital.com/auto-draft", "1.3.0", """{"kind":"installer","registryKey":"AutoDraft","exe":["AutoDraft.exe"]}""")) + "]}";
}
