using System.Collections.Immutable;
using System.Globalization;

namespace SurveyX.Engine.Core;

/// <summary>Versioned, immutable survey dataset. X/Y order is explicit: easting/northing or longitude/latitude.
/// Heights are optional metres in the declared vertical reference; never automatically transformed.</summary>
public sealed record SurveyPoint(string Id, double X, double Y, double? Z = null);
public sealed record SurveyProject(int Schema, Guid Id, int Revision, string Name, int Epsg,
    string VerticalReference, string? SourceSha256, ImmutableArray<SurveyPoint> Points)
{
    public const int MaxPoints = 100_000;
    public const int CurrentSchema = 1;

    public static bool IsUtm(int epsg) => epsg is >= 32601 and <= 32660 or >= 32701 and <= 32760;
    public static bool Supported(int epsg) => epsg is 0 or 4326 || IsUtm(epsg);
    public string CrsLabel => Epsg == 0 ? "Local grid (metres; no earth reference)" : "EPSG:" + Epsg.ToString(CultureInfo.InvariantCulture);
    public bool IsMetric => Epsg != 4326;

    public static SurveyProject Create(string name, int epsg, IEnumerable<SurveyPoint> points, string vertical = "Unknown",
        string? sourceHash = null) =>
        new SurveyProject(CurrentSchema, Guid.NewGuid(), 1, name.Trim(), epsg, vertical.Trim(), sourceHash,
            points.Take(MaxPoints + 1).ToImmutableArray()).Validate();

    public SurveyProject Validate()
    {
        if (Schema != CurrentSchema || Id == Guid.Empty || Revision < 1 || !ValidLabel(Name, 100)
            || !ValidLabel(VerticalReference, 100) || !Supported(Epsg) || Points.IsDefault
            || Points.Length is < 1 or > MaxPoints
            || (SourceSha256 is not null && (SourceSha256.Length != 64 || !SourceSha256.All(char.IsAsciiHexDigit))))
            throw new ArgumentException("Project metadata, schema or point count is invalid.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var point in Points)
        {
            ValidatePoint(point, Epsg);
            if (!ids.Add(point.Id)) throw new ArgumentException("Duplicate point identifiers are not allowed.");
        }
        return this;
    }

    public static void ValidatePoint(SurveyPoint? point, int epsg)
    {
        if (point is null || !Supported(epsg) || string.IsNullOrWhiteSpace(point.Id) ||
            point.Id.Length > 64 || !char.IsAsciiLetterOrDigit(point.Id[0]) ||
            !point.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ||
            !double.IsFinite(point.X) || !double.IsFinite(point.Y) || Math.Abs(point.X) > 1e9 || Math.Abs(point.Y) > 1e9 ||
            (point.Z is double z && (!double.IsFinite(z) || Math.Abs(z) > 1e7)))
            throw new ArgumentException("Invalid point identifier, finite coordinate or height.");
        if (epsg == 4326 && (point.X is < -180 or > 180 || point.Y is < -90 or > 90))
            throw new ArgumentException("Longitude/latitude is outside its valid range.");
        if (IsUtm(epsg) && (point.X is < 100_000 or > 900_000 || point.Y is < 0 or > 10_000_000))
            throw new ArgumentException("Coordinate is outside the supported UTM numeric range.");
    }

    public SurveyProject Edit(int index, SurveyPoint replacement) =>
        (this with { Revision = checked(Revision + 1), Points = Points.SetItem(index, replacement) }).Validate();

    public SurveyProject ConvertTo(int target, CancellationToken cancellationToken = default)
    {
        Validate();
        if (target == Epsg) return this;
        if (target == 0 || Epsg == 0 || !Supported(target)) throw new ArgumentException("A local or unsupported CRS cannot be transformed.");
        var converted = ImmutableArray.CreateBuilder<SurveyPoint>(Points.Length);
        foreach (var p in Points)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var geo = Epsg == 4326 ? (p.X, p.Y) : Wgs84Utm.Inverse(p.X, p.Y, Epsg);
            var xy = target == 4326 ? geo : Wgs84Utm.Forward(geo.Item1, geo.Item2, target);
            converted.Add(p with { X = xy.Item1, Y = xy.Item2 });
        }
        return (this with { Epsg = target, Revision = checked(Revision + 1), Points = converted.MoveToImmutable() }).Validate();
    }

    private static bool ValidLabel(string? value, int max) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= max && value.All(c => !char.IsControl(c));
}

/// <summary>Restricted WGS84 UTM series (ordinary 6-degree zones only), no datum or height transformation.
/// Preview algorithm requires independent control-point acceptance before field use.</summary>
public static class Wgs84Utm
{
    private const double A = 6378137.0, F = 1 / 298.257223563, K = 0.9996;
    private const double E2 = F * (2 - F), EP2 = E2 / (1 - E2), Rad = Math.PI / 180;
    private static (int Zone, bool South) Zone(int epsg) => SurveyProject.IsUtm(epsg)
        ? (epsg % 100, epsg >= 32700) : throw new ArgumentException("Select WGS84 UTM EPSG 32601–32660 or 32701–32760.");
    private static double Meridional(double p) =>
        A * ((1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 * E2 * E2 / 256) * p
        - (3 * E2 / 8 + 3 * E2 * E2 / 32 + 45 * E2 * E2 * E2 / 1024) * Math.Sin(2 * p)
        + (15 * E2 * E2 / 256 + 45 * E2 * E2 * E2 / 1024) * Math.Sin(4 * p)
        - 35 * E2 * E2 * E2 / 3072 * Math.Sin(6 * p));

    private static void Domain(double lon, double lat, int zone, bool south)
    {
        if (!double.IsFinite(lon) || !double.IsFinite(lat) || lon < -180.0000001 || lon > 180.0000001 ||
            lat < -80.0000001 || lat > 84.0000001 || (south ? lat > 1e-7 : lat < -1e-7) ||
            Math.Abs(lon - (zone * 6 - 183)) > 3.0000001)
            throw new ArgumentException("Coordinate is outside the selected ordinary UTM zone or hemisphere.");
    }

    public static (double Easting, double Northing) Forward(double lon, double lat, int epsg)
    {
        var (zone, south) = Zone(epsg);
        Domain(lon, lat, zone, south);
        double p = lat * Rad, sin = Math.Sin(p), cos = Math.Cos(p), tan = Math.Tan(p);
        double n = A / Math.Sqrt(1 - E2 * sin * sin), t = tan * tan, c = EP2 * cos * cos;
        double d = (lon - (zone * 6 - 183)) * Rad * cos;
        double x = 500000 + K * n * (d + (1 - t + c) * Math.Pow(d, 3) / 6
            + (5 - 18 * t + t * t + 72 * c - 58 * EP2) * Math.Pow(d, 5) / 120);
        double y = K * (Meridional(p) + n * tan * (d * d / 2 + (5 - t + 9 * c + 4 * c * c) * Math.Pow(d, 4) / 24
            + (61 - 58 * t + t * t + 600 * c - 330 * EP2) * Math.Pow(d, 6) / 720)) + (south ? 10000000 : 0);
        return (x, y);
    }

    public static (double Longitude, double Latitude) Inverse(double x, double y, int epsg)
    {
        var (zone, south) = Zone(epsg);
        SurveyProject.ValidatePoint(new("P", x, y), epsg);
        double mu = (y - (south ? 10000000 : 0)) / (K * A * (1 - E2 / 4 - 3 * E2 * E2 / 64 - 5 * E2 * E2 * E2 / 256));
        double e1 = (1 - Math.Sqrt(1 - E2)) / (1 + Math.Sqrt(1 - E2));
        double p = mu + (3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32) * Math.Sin(2 * mu)
            + (21 * e1 * e1 / 16 - 55 * Math.Pow(e1, 4) / 32) * Math.Sin(4 * mu)
            + 151 * Math.Pow(e1, 3) / 96 * Math.Sin(6 * mu) + 1097 * Math.Pow(e1, 4) / 512 * Math.Sin(8 * mu);
        double sin = Math.Sin(p), cos = Math.Cos(p), t = Math.Pow(Math.Tan(p), 2), c = EP2 * cos * cos;
        double n = A / Math.Sqrt(1 - E2 * sin * sin), r = A * (1 - E2) / Math.Pow(1 - E2 * sin * sin, 1.5), d = (x - 500000) / (n * K);
        double lat = (p - n * Math.Tan(p) / r * (d * d / 2 - (5 + 3 * t + 10 * c - 4 * c * c - 9 * EP2) * Math.Pow(d, 4) / 24
            + (61 + 90 * t + 298 * c + 45 * t * t - 252 * EP2 - 3 * c * c) * Math.Pow(d, 6) / 720)) / Rad;
        double lon = zone * 6 - 183 + (d - (1 + 2 * t + c) * Math.Pow(d, 3) / 6
            + (5 - 2 * c + 28 * t - 3 * c * c + 8 * EP2 + 24 * t * t) * Math.Pow(d, 5) / 120) / cos / Rad;
        Domain(lon, lat, zone, south);
        return (Math.Clamp(lon, -180, 180), Math.Clamp(lat, -80, 84));
    }
}
