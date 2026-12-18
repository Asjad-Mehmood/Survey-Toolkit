using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using SurveyX.Toolkit.Tools;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>What Home shows from SurveyX besides the tools: the latest articles from the blog and the latest
/// questions about the programs from the community. Read when the Toolkit opens and kept on this PC, so the last
/// ones show offline too. Only titles, dates and website links are read; nothing about the person is sent.</summary>
internal sealed partial class ToolkitWindow
{
    private sealed record Article(string Title, string Url, DateTimeOffset? Date, string Summary);
    private const string ArticlesKey = "home-articles", QuestionsKey = "home-questions";
    private List<Article> _articles = [];
    private List<Question> _questions = [];
    private int _communityMembers;

    private void LoadKeptFeeds()
    {
        if (_sample)
        {
            var now = DateTimeOffset.Now;
            _articles =
            [
                new("Cut and Fill Volume Calculation: Grid Method With a Worked Example", "https://blog.surveyxdigital.com/", now.AddDays(-1), "Calculate cut and fill from existing and design levels, cell by cell."),
                new("Traverse Adjustment by the Bowditch Rule, Step by Step", "https://blog.surveyxdigital.com/", now.AddDays(-4), "Close a traverse and spread the misclosure the way most offices do."),
                new("Setting Out a Road Curve From Chainages", "https://blog.surveyxdigital.com/", now.AddDays(-9), "Tangent lengths, deflection angles and offsets for every peg."),
            ];
            _questions =
            [
                new("How do I keep all SurveyX programs up to date?", "https://community.surveyxdigital.com/", 1, false),
                new("Windows says it protected my PC when I install SurveyX software. Is it safe?", "https://community.surveyxdigital.com/", 1, true),
                new("Excel to KML says my file has no coordinates. What's wrong?", "https://community.surveyxdigital.com/", 1, true),
            ];
            _communityMembers = 7;
            return;
        }
        try
        {
            if (_store.Read(ArticlesKey) is { } a && JsonNode.Parse(a) is JsonArray arts)
                _articles = [.. arts.OfType<JsonObject>().Select(o => new Article((string?)o["t"] ?? "", (string?)o["u"] ?? "",
                    DateTimeOffset.TryParse((string?)o["d"], out var d) ? d : null, (string?)o["s"] ?? "")).Where(x => x.Title.Length > 0 && SiteHosts.IsAllowedUrl(x.Url))];
            if (_store.Read(QuestionsKey) is { } q && JsonNode.Parse(q) is JsonArray qs)
                _questions = [.. qs.OfType<JsonObject>().Select(o => new Question((string?)o["t"] ?? "", (string?)o["u"] ?? "", (int?)o["a"] ?? 0, (bool?)o["s"] ?? false))
                    .Where(x => x.Title.Length > 0 && SiteHosts.IsAllowedUrl(x.Url))];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
    }

    /// <summary>Reads the blog and the community, keeps them, and redraws Home.</summary>
    private async Task LoadFeedsAsync()
    {
        if (_sample) return;
        var articles = await ArticlesAsync();
        if (articles.Count > 0)
        {
            _articles = articles;
            _store.Write(ArticlesKey, new JsonArray([.. articles.Select(x => (JsonNode)new JsonObject
            {
                ["t"] = x.Title, ["u"] = x.Url, ["d"] = x.Date?.ToString("O", System.Globalization.CultureInfo.InvariantCulture), ["s"] = x.Summary,
            })]).ToJsonString());
        }
        if (await LoadCommunityAsync() is { } feed)
        {
            _questions = [.. feed.Questions];
            _store.Write(QuestionsKey, new JsonArray([.. feed.Questions.Select(x => (JsonNode)new JsonObject
            {
                ["t"] = x.Title, ["u"] = x.Url, ["a"] = x.Answers, ["s"] = x.Solved,
            })]).ToJsonString());
        }
        QueueRender();
    }

    /// <summary>The three newest articles from blog.surveyxdigital.com/feed.xml (RSS).</summary>
    private async Task<List<Article>> ArticlesAsync()
    {
        try
        {
            string xml = await s_http.GetStringAsync("https://blog.surveyxdigital.com/feed.xml", _life.Token);
            if (xml.Length > 2_000_000) return [];
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2_000_000 });
            var doc = XDocument.Load(reader);
            return [.. doc.Descendants("item").Select(i =>
            {
                string title = ((string?)i.Element("title") ?? "").Trim(), url = ((string?)i.Element("link") ?? "").Trim();
                string summary = ((string?)i.Element("description") ?? "").Trim();
                if (summary.Length > 160) summary = summary[..157].TrimEnd() + "…";
                DateTimeOffset? date = DateTimeOffset.TryParse((string?)i.Element("pubDate"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
                return new Article(title, url, date, summary);
            }).Where(a => a.Title.Length > 0 && SiteHosts.IsAllowedUrl(a.Url)).Take(3)];
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or XmlException or InvalidOperationException) { return []; }
    }
}
