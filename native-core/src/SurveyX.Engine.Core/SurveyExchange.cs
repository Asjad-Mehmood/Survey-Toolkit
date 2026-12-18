using System.Collections.Immutable;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace SurveyX.Engine.Core;

/// <summary>Bounded, local exchange formats. Stream ownership remains with the caller.
/// Spreadsheet macros, external links and formulas are never executed. No network or filesystem access.</summary>
public static class SurveyExchange
{
    public const int MaxInputBytes = 32 * 1024 * 1024;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, MaxDepth = 16 };
    private static string N(double value) => value.ToString("G17", Invariant);
    public static double Number(string value)
    {
        if (!double.TryParse(value.Trim(), NumberStyles.Float, Invariant, out var d) || !double.IsFinite(d))
            throw new FormatException("Expected a finite number with invariant decimal point.");
        return d;
    }

    private static byte[] ReadBounded(Stream input, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        byte[] block = new byte[65536];
        int n;
        while ((n = input.Read(block, 0, block.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            if (buffer.Length + n > MaxInputBytes) throw new FormatException("File exceeds the 32 MiB preview input limit.");
            buffer.Write(block, 0, n);
        }
        return buffer.ToArray();
    }

    public static SurveyProject ImportCsv(Stream input, string name, int epsg, string verticalReference, CancellationToken token = default)
    {
        var bytes = ReadBounded(input, token);
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
        IEnumerable<string[]> Rows()
        {
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(line)) continue;
                yield return ParseCsvLine(line);
            }
        }
        return ProjectFromRows(Rows(), name, epsg, verticalReference, Convert.ToHexString(SHA256.HashData(bytes)), token);
    }

    private static string[] ParseCsvLine(string line)
    {
        if (line.Length > 4096) throw new FormatException("CSV row exceeds 4096 characters.");
        var fields = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, ended = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; }
                    else { quoted = false; ended = true; }
                }
                else field.Append(c);
            }
            else if (c == ',') { fields.Add(field.ToString()); field.Clear(); ended = false; }
            else if (c == '"' && !ended && field.Length == 0) quoted = true;
            else if (c == '"' || ended) throw new FormatException("Malformed quoted CSV field.");
            else field.Append(c);
        }
        if (quoted) throw new FormatException("Multiline or unclosed CSV field is not supported.");
        fields.Add(field.ToString());
        return fields.ToArray();
    }

    private static SurveyProject ProjectFromRows(IEnumerable<string[]> rows, string name, int epsg, string verticalReference, string sha, CancellationToken token)
    {
        using var iterator = rows.GetEnumerator();
        if (!iterator.MoveNext()) throw new FormatException("No input rows.");
        var headers = iterator.Current.Select(x => x.Trim().ToLowerInvariant()).ToArray();
        string[] expected = epsg == 4326 ? ["id", "longitude", "latitude", "elevation"] : ["id", "easting", "northing", "elevation"];
        if (!(headers.SequenceEqual(expected.Take(headers.Length)) || headers.SequenceEqual(new[]{"id","x","y"}.Take(headers.Length)) ||
            headers.SequenceEqual(new[]{"id","x","y","z"})) || headers.Length is < 3 or > 4)
            throw new FormatException("Expected ID, X, Y, optional Z (or explicit coordinate headers matching the selected CRS).");
        var points = ImmutableArray.CreateBuilder<SurveyPoint>();
        int row = 1;
        while (iterator.MoveNext())
        {
            token.ThrowIfCancellationRequested(); row++;
            if (points.Count >= SurveyProject.MaxPoints) throw new FormatException("Point count exceeds preview limit.");
            var f = iterator.Current;
            if (f.Length != headers.Length) throw new FormatException($"Wrong number of fields in row {row}.");
            try
            {
                var point = new SurveyPoint(f[0].Trim(), Number(f[1]), Number(f[2]), f.Length == 4 && !string.IsNullOrWhiteSpace(f[3]) ? Number(f[3]) : null);
                SurveyProject.ValidatePoint(point, epsg); points.Add(point);
            }
            catch (Exception e) when (e is ArgumentException or FormatException) { throw new FormatException($"Invalid point in row {row}.", e); }
        }
        return SurveyProject.Create(name, epsg, points, verticalReference, sha);
    }

    private static XDocument ReadXml(ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name) ?? throw new FormatException("Required spreadsheet part missing.");
        if (entry.Length > MaxInputBytes) throw new FormatException("Spreadsheet XML part is too large.");
        using var stream = entry.Open();
        using var xr = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = MaxInputBytes, MaxCharactersFromEntities = 0 });
        return XDocument.Load(xr);
    }

    public static SurveyProject ImportExcel(Stream input, string name, int epsg, string verticalReference, string? worksheet, CancellationToken token = default)
    {
        var bytes = ReadBounded(input, token);
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        if (archive.Entries.Count > 512 || archive.Entries.Sum(e => e.Length > MaxInputBytes ? MaxInputBytes + 1L : e.Length) > 96L * 1024 * 1024)
            throw new FormatException("Spreadsheet expansion exceeds preview limits.");
        if (archive.Entries.Select(e => e.FullName).Distinct(StringComparer.Ordinal).Count() != archive.Entries.Count)
            throw new FormatException("Spreadsheet has duplicate archive paths.");
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        var sheets = ReadXml(archive, "xl/workbook.xml").Descendants(s + "sheet").ToArray();
        var sheet = string.IsNullOrWhiteSpace(worksheet) ? (sheets.Length == 1 ? sheets[0] : null)
            : sheets.SingleOrDefault(x => (string?)x.Attribute("name") == worksheet);
        if (sheet is null) throw new FormatException("Enter the exact worksheet name when a workbook contains multiple sheets.");
        var relationship = (string?)sheet.Attribute(r + "id") ?? throw new FormatException("Worksheet relationship missing.");
        var target = ReadXml(archive, "xl/_rels/workbook.xml.rels").Descendants(rel + "Relationship")
            .SingleOrDefault(x => (string?)x.Attribute("Id") == relationship);
        if (target is null || (string?)target.Attribute("TargetMode") == "External" ||
            !((string?)target.Attribute("Type") ?? "").EndsWith("/worksheet", StringComparison.Ordinal))
            throw new FormatException("External or unsupported worksheet relationship.");
        string raw = (string?)target.Attribute("Target") ?? "";
        string path = raw.StartsWith('/') ? raw.TrimStart('/') : "xl/" + raw;
        if (!path.StartsWith("xl/worksheets/", StringComparison.Ordinal) || !path.EndsWith(".xml", StringComparison.Ordinal) ||
            path.Contains("..", StringComparison.Ordinal) || path.Contains('\\') || path.Contains(':'))
            throw new FormatException("Unsupported worksheet path.");
        string[] shared = archive.GetEntry("xl/sharedStrings.xml") is null ? [] :
            ReadXml(archive, "xl/sharedStrings.xml").Descendants(s + "si").Select(x => string.Concat(x.Descendants(s + "t").Select(t=>t.Value))).ToArray();
        var xml = ReadXml(archive, path);
        IEnumerable<string[]> Rows()
        {
            int width = 0;
            foreach (var row in xml.Descendants(s + "row"))
            {
                token.ThrowIfCancellationRequested();
                var fields = new string[4];
                Array.Fill(fields, "");
                int largest = 0;
                var seen = new HashSet<int>();
                foreach (var cell in row.Elements(s + "c"))
                {
                    string address = (string?)cell.Attribute("r") ?? "";
                    if (address.Length < 2 || address[0] is < 'A' or > 'D' || !address[1..].All(char.IsAsciiDigit))
                        throw new FormatException("Use a point worksheet with only columns A–D (remove extra formatted/data columns).");
                    int index = address[0] - 'A';
                    if (!seen.Add(index)) throw new FormatException("Duplicate worksheet cell.");
                    string? type = (string?)cell.Attribute("t");
                    string? value = (string?)cell.Element(s + "v");
                    if (cell.Element(s + "f") is not null && value is null) throw new FormatException("Formula cell has no cached value; formulas are not evaluated.");
                    if (type == "s")
                    {
                        if (!int.TryParse(value, NumberStyles.None, Invariant, out int i) || i < 0 || i >= shared.Length) throw new FormatException("Invalid shared string.");
                        value = shared[i];
                    }
                    else if (type == "inlineStr") value = string.Concat(cell.Descendants(s + "t").Select(t => t.Value));
                    else if (type is not (null or "n" or "str")) throw new FormatException("Unsupported cell type in point worksheet.");
                    fields[index] = value ?? ""; largest = Math.Max(largest, index + 1);
                }
                if (fields.All(string.IsNullOrWhiteSpace)) continue;
                if (width == 0) width = largest;
                if (largest > width) throw new FormatException("Unexpected extra column.");
                yield return fields.Take(width).ToArray();
            }
        }
        return ProjectFromRows(Rows(), name, epsg, verticalReference, Convert.ToHexString(SHA256.HashData(bytes)), token);
    }

    public static void WriteProject(Stream output, SurveyProject project)
    {
        project.Validate(); JsonSerializer.Serialize(output, project, Json);
    }
    public static SurveyProject ReadProject(Stream input, CancellationToken token = default)
    {
        var bytes = ReadBounded(input, token);
        return (JsonSerializer.Deserialize<SurveyProject>(bytes, Json) ?? throw new FormatException("Missing project.")).Validate();
    }

    public static void WriteCsv(Stream output, SurveyProject p, CancellationToken token = default)
    {
        p.Validate();
        using var writer = new StreamWriter(output, new UTF8Encoding(false), 65536, leaveOpen: true);
        writer.WriteLine(p.Epsg == 4326 ? "id,longitude,latitude,elevation" : "id,easting,northing,elevation");
        foreach (var pt in p.Points)
        {
            token.ThrowIfCancellationRequested();
            // ID is restricted to an alphanumeric first character; cannot become a spreadsheet formula.
            writer.WriteLine($"{pt.Id},{N(pt.X)},{N(pt.Y)},{(pt.Z.HasValue ? N(pt.Z.Value) : "")}");
        }
    }

    public static void WriteGeoJson(Stream output, SurveyProject project, CancellationToken token = default)
    {
        var p = project.ConvertTo(4326, token);
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject(); writer.WriteString("type", "FeatureCollection"); writer.WriteStartArray("features");
        foreach (var pt in p.Points)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteStartObject(); writer.WriteString("type", "Feature"); writer.WriteStartObject("properties"); writer.WriteString("id", pt.Id); writer.WriteEndObject();
            writer.WriteStartObject("geometry"); writer.WriteString("type", "Point"); writer.WriteStartArray("coordinates"); writer.WriteNumberValue(pt.X); writer.WriteNumberValue(pt.Y);
            writer.WriteEndArray(); writer.WriteEndObject(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject(); writer.Flush();
    }

    public static void WriteKml(Stream output, SurveyProject project, CancellationToken token = default)
    {
        var p = project.ConvertTo(4326, token);
        const string ns = "http://www.opengis.net/kml/2.2";
        using var w = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, CloseOutput = false });
        w.WriteStartDocument(); w.WriteStartElement("kml", ns); w.WriteStartElement("Document", ns); w.WriteElementString("name", ns, p.Name);
        foreach (var pt in p.Points)
        {
            token.ThrowIfCancellationRequested();
            w.WriteStartElement("Placemark", ns); w.WriteElementString("name", ns, pt.Id); w.WriteStartElement("Point", ns);
            w.WriteElementString("coordinates", ns, N(pt.X) + "," + N(pt.Y)); w.WriteEndElement(); w.WriteEndElement();
        }
        w.WriteEndElement(); w.WriteEndElement(); w.WriteEndDocument();
    }

    public static void WriteKmz(Stream output, SurveyProject project, CancellationToken token = default)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        using var entry = zip.CreateEntry("doc.kml", CompressionLevel.Optimal).Open();
        WriteKml(entry, project, token);
    }

    public static void WriteDxf(Stream output, SurveyProject p, bool connectInOrder, CancellationToken token = default)
    {
        p.Validate(); if (!p.IsMetric) throw new ArgumentException("DXF requires local or UTM metre coordinates.");
        using var w = new StreamWriter(output, Encoding.ASCII, 65536, leaveOpen: true);
        void G(int code, string value) { w.WriteLine(code.ToString(Invariant)); w.WriteLine(value); }
        void P(SurveyPoint pt, int offset) { G(10 + offset, N(pt.X)); G(20 + offset, N(pt.Y)); G(30 + offset, N(pt.Z ?? 0)); }
        G(0,"SECTION"); G(2,"HEADER"); G(9,"$ACADVER"); G(1,"AC1009"); G(0,"ENDSEC");
        G(0,"SECTION"); G(2,"TABLES"); G(0,"TABLE"); G(2,"LAYER"); G(70,"2");
        foreach (var layer in new[]{"SURVEY_POINTS","SURVEY_LINES"}) { G(0,"LAYER");G(2,layer);G(70,"0");G(62,"7");G(6,"CONTINUOUS"); }
        G(0,"ENDTAB");G(0,"ENDSEC");G(0,"SECTION");G(2,"ENTITIES");
        for(int i=0;i<p.Points.Length;i++)
        {
            token.ThrowIfCancellationRequested(); var pt=p.Points[i]; G(0,"POINT");G(8,"SURVEY_POINTS");P(pt,0);
            if (connectInOrder && i > 0) { G(0,"LINE");G(8,"SURVEY_LINES");P(p.Points[i-1],0);P(pt,1); }
        }
        G(0,"ENDSEC");G(0,"EOF");
    }

    public static string Report(SurveyProject p)
    {
        p.Validate();
        string heights = p.Points.Count(x => x.Z.HasValue).ToString(Invariant);
        return $"SurveyX engineering preview\nSchema: {p.Schema}\nProject: {p.Name}\nID: {p.Id:D}\nRevision: {p.Revision}\nCRS: {p.CrsLabel}\n" +
            $"Vertical reference: {p.VerticalReference}\nSource SHA-256: {p.SourceSha256 ?? "Not imported"}\nPoint count: {p.Points.Length}\nHeights supplied: {heights}\n" +
            $"X range: {N(p.Points.Min(x=>x.X))} – {N(p.Points.Max(x=>x.X))}\nY range: {N(p.Points.Min(x=>x.Y))} – {N(p.Points.Max(x=>x.Y))}\n" +
            "Coordinates use X/Y order. KML and GeoJSON omit heights; vertical datum is not transformed. DXF uses metres and missing Z=0.\n" +
            "Preview: no accuracy, engineering suitability, datum conversion, ground scale or design-standard compliance is certified.\n";
    }
}
