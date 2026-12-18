using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SurveyX.Toolkit.Infrastructure;

public sealed record RoadProCommand(string Shortcut, string FullName, string Description);
public sealed record RoadProReference(string Version, ImmutableArray<RoadProCommand> Commands);
public enum CadCompatibility { SupportedSeries, TooOld, UnsupportedEdition, Unknown }

/// <summary>Audited RoadPro commands are display/copy-only, never sent to CAD or evaluated.</summary>
public static class RoadProIntegration
{
    public const string ProductCode = "{6B1A3C52-2F0E-4E8B-9C41-52A7D3F0B1E4}";
    public const string UpgradeCode = "{0C5E9D17-8A4B-4F63-B2E1-7D9A6C3E5F20}";
    public const string Page = "https://www.surveyxdigital.com/roadpro";
    public const string Guide = Page + "/RoadPro_User_Guide.pdf";
    public const string Shortcuts = Page + "/RoadPro_Shortcuts.xlsx";

    public static RoadProReference BuiltIn { get; } = new("3.7.1",
    [
        new("RDP", "ROADPRO", "Build a road from a centre line."),
        new("RDR", "ROADREPORT", "Generate road quantities and an Excel report."),
        new("RDRAD", "ROADRADIUS", "Label curve radius and tangent points."),
        new("RDSEC", "ROADSECTIONS", "Label straight sections."),
        new("RDX", "ROADXSEC", "Generate cross sections."),
        new("RDW", "ROADWIDEN", "Add lane widening."),
        new("RDT", "ROADTAPER", "Change road width through a taper."),
        new("RDJ", "ROADJUNCTION", "Design a junction or tie-in."),
        new("RDRB", "ROADROUNDABOUT", "Design a roundabout."),
        new("RDPV", "ROADPAVEMENT", "Design asphalt or concrete pavement."),
        new("RDM", "ROADMARK", "Generate road markings."),
        new("RDL", "ROADLINE", "Place barriers, cones or kerbs along a line."),
        new("RDC", "ROADCORRIDOR", "Configure corridor lanes, median and drainage."),
        new("RDU", "ROADUPDATE", "Redraw an edited road."),
        new("RDER", "ROADEDITRADIUS", "Edit a curve radius."),
        new("RDB", "ROADREBUILD", "Rebuild a road from its edited centre line."),
        new("RDLIVE", "ROADLIVE", "Toggle live road rebuilding."),
        new("RDPF", "ROADPROFILE", "Design road levels and vertical profiles."),
        new("RDSE", "ROADSUPER", "Design superelevation."),
        new("RDSP", "ROADSPIRAL", "Design spiral transitions."),
        new("RDC3D", "ROADCIVIL", "Exchange alignments and surfaces with Civil 3D."),
        new("RDLX", "ROADLANDXML", "Export a LandXML alignment."),
        new("RDLXI", "ROADLANDXMLIN", "Import LandXML alignments."),
        new("RDINSTALL", "ROADPROINSTALL", "Register RoadPro using its own supported installer command."),
        new("RDUNINSTALL", "ROADPROUNINSTALL", "Remove RoadPro from the Startup Suite."),
        new("RDHELP", "ROADHELP", "Open RoadPro command help."),
        new("RDHUB", "ROADPROHUB", "Open RoadPro Hub."),
        new("ROADPRORESET", "ROADPRORESET", "Reset RoadPro settings; review before use.")
    ]);

    public static bool IsMaintenance(RoadProCommand command) =>
        command.FullName is "ROADPROINSTALL" or "ROADPROUNINSTALL" or "ROADPRORESET";

    public static RoadProReference? Parse(ReadOnlyMemory<byte> json)
    {
        if (json.Length is <= 0 or > 128 * 1024) return null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schema", out var schema) ||
                schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int value) || value != 1 ||
                Text(root, "version", 32) is not { } version || ReadOnlyToolInventory.VersionText(version) != version ||
                !root.TryGetProperty("commands", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 100) return null;
            var reviewed = BuiltIn.Commands.ToDictionary(c => c.FullName, StringComparer.Ordinal);
            var result = ImmutableArray.CreateBuilder<RoadProCommand>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    Text(item, "full", 40) is not { } full || !reviewed.TryGetValue(full, out var known)) continue;
                string? shortcut = Text(item, "short", 40);
                if (shortcut == "—" && full == "ROADPRORESET") shortcut = full;
                if (shortcut != known.Shortcut || !seen.Add(full) || Text(item, "text", 2000) is not { } description) return null;
                result.Add(known with { Description = description });
            }
            return result.Count > 0 ? new(version, result.ToImmutable()) : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement value, string name, int max) =>
        value.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String &&
        p.GetString() is { Length: > 0 } text && text.Length <= max && !text.Any(char.IsControl) ? text : null;

    public static CadCompatibility Compatibility(string series, string name)
    {
        if (name.Contains("AutoCAD LT", StringComparison.OrdinalIgnoreCase)) return CadCompatibility.UnsupportedEdition;
        if (!name.Contains("AutoCAD", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("Civil 3D", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("Map 3D", StringComparison.OrdinalIgnoreCase)) return CadCompatibility.Unknown;
        var m = Regex.Match(series, @"^R(\d{1,2})\.(\d{1,2})$", RegexOptions.CultureInvariant);
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out int major) || !int.TryParse(m.Groups[2].Value, out int minor))
            return CadCompatibility.Unknown;
        return major > 19 || (major == 19 && minor >= 1) ? CadCompatibility.SupportedSeries : CadCompatibility.TooOld;
    }

    public static int? Year(string series) => series switch
    {
        "R19.0" => 2013, "R19.1" => 2014, "R20.0" => 2015, "R20.1" => 2016, "R21.0" => 2017,
        "R22.0" => 2018, "R23.0" => 2019, "R23.1" => 2020, "R24.0" => 2021, "R24.1" => 2022,
        "R24.2" => 2023, "R24.3" => 2024, "R25.0" => 2025, "R25.1" => 2026, "R25.2" => 2027, _ => null
    };

    public static string? ReadPluginVersion(string file)
    {
        using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length <= 0) return null;
        byte[] bytes = new byte[(int)Math.Min(input.Length, 8192)];
        input.ReadExactly(bytes);
        var m = Regex.Match(System.Text.Encoding.Latin1.GetString(bytes),
            @"Version\s*:\s*(\d+(?:\.\d+){0,3})(?![\d.])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
        return m.Success ? ReadOnlyToolInventory.VersionText(m.Groups[1].Value) : null;
    }

    /// <summary>Candidate descriptor only. Do not place in an autoload directory until approved.</summary>
    public static string CreateManifest(string version)
    {
        if (ReadOnlyToolInventory.VersionText(version) != version) throw new ArgumentException("Invalid version.", nameof(version));
        return new XDocument(new XElement("ApplicationPackage",
            new XAttribute("SchemaVersion", "1.0"), new XAttribute("AppVersion", version),
            new XAttribute("Name", "RoadPro"), new XAttribute("Author", "SurveyX Digital"),
            new XAttribute("AutodeskProduct", "AutoCAD"), new XAttribute("ProductType", "Application"),
            new XAttribute("ProductCode", ProductCode), new XAttribute("UpgradeCode", UpgradeCode),
            new XElement("CompanyDetails", new XAttribute("Name", "SurveyX Digital"), new XAttribute("Url", Page)),
            Runtime(), new XElement("Components", Runtime(), new XElement("ComponentEntry",
                new XAttribute("AppName", "RoadPro"), new XAttribute("Version", version),
                new XAttribute("ModuleName", "./Contents/RoadPro.lsp"), new XAttribute("LoadOnAutoCADStartup", "True"))))).ToString();
        static XElement Runtime() => new("RuntimeRequirements", new XAttribute("OS", "Win64"),
            new XAttribute("Platform", "AutoCAD*"), new XAttribute("SeriesMin", "R19.1"));
    }

    public static bool IsExpectedManifest(Stream input, string? installedVersion)
    {
        if (installedVersion is null || !input.CanSeek || input.Length is <= 0 or > 64 * 1024) return false;
        try
        {
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536
            });
            var root = XDocument.Load(reader).Root;
            var components = root?.Elements("Components").ToArray();
            if (root is null || root.Name != "ApplicationPackage" || (string?)root.Attribute("AppVersion") != installedVersion ||
                !string.Equals((string?)root.Attribute("ProductCode"), ProductCode, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals((string?)root.Attribute("UpgradeCode"), UpgradeCode, StringComparison.OrdinalIgnoreCase) ||
                components is not { Length: 1 }) return false;
            var entries = components[0].Elements("ComponentEntry").ToArray();
            return entries is { Length: 1 } && root.Descendants("ComponentEntry").Count() == 1 &&
                (string?)entries[0].Attribute("AppName") == "RoadPro" && (string?)entries[0].Attribute("ModuleName") == "./Contents/RoadPro.lsp" &&
                (string?)entries[0].Attribute("Version") == installedVersion &&
                string.Equals((string?)entries[0].Attribute("LoadOnAutoCADStartup"), "True", StringComparison.OrdinalIgnoreCase) &&
                root.Descendants("RuntimeRequirements").All(r => (string?)r.Attribute("OS") == "Win64" &&
                    (string?)r.Attribute("SeriesMin") == "R19.1" && (string?)r.Attribute("Platform") == "AutoCAD*") &&
                root.Elements("RuntimeRequirements").Count() == 1 && components[0].Elements("RuntimeRequirements").Count() == 1;
        }
        catch (XmlException) { return false; }
    }
}
