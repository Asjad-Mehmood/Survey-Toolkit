using System.Collections.Immutable;

namespace SurveyX.Engine.Core;

public sealed record SegmentResult(double DistanceMetres, double? GridBearingDegrees, double? RiseMetres, double? GradePercent, double? SlopeDegrees);
public sealed record TraverseLeg(double East, double North);
public sealed record TraverseResult(double LengthMetres, double EastMisclosure, double NorthMisclosure, double MisclosureMetres, ImmutableArray<TraverseLeg> Adjusted);
public sealed record LevelObservation(double Backsight, double Foresight);
public sealed record LevelResult(ImmutableArray<double> ReducedLevels, double? Misclosure);
public sealed record StationResult(double Station, double RightOffset, double Easting, double Northing);
public sealed record CircularArcResult(double Length, double X, double Y, double TangentBearing);
public sealed record CurveResult(double Elevation, double GradePercent, double? TurningStation);
public sealed record EarthworkResult(double Area, double Cut, double Fill, double NetCut);

/// <summary>Deterministic preview engineering functions in grid metres. No ground scale, datum,
/// tolerance standard, design approval or field accuracy is inferred.</summary>
public static class SurveyCalculations
{
    private static void Finite(params double[] numbers)
    {
        if (numbers.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1e12))
            throw new ArgumentException("Expected finite bounded engineering inputs.");
    }
    private static double Cross(SurveyPoint a, SurveyPoint b, SurveyPoint c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    public static SegmentResult Segment(SurveyPoint a, SurveyPoint b, int epsg)
    {
        if (epsg == 4326) throw new ArgumentException("Convert to a metre-based CRS first.");
        SurveyProject.ValidatePoint(a, epsg); SurveyProject.ValidatePoint(b, epsg);
        double dx = b.X - a.X, dy = b.Y - a.Y, run = Math.Sqrt(dx * dx + dy * dy);
        double? rise = a.Z.HasValue && b.Z.HasValue ? b.Z.Value - a.Z.Value : null;
        double? bearing = run == 0 ? null : (Math.Atan2(dx, dy) * 180 / Math.PI + 360) % 360;
        double? grade = run > 0 && rise.HasValue ? rise.Value / run * 100 : null;
        double? angle = run > 0 && rise.HasValue ? Math.Atan2(rise.Value, run) * 180 / Math.PI : null;
        return new(run, bearing, rise, grade, angle);
    }

    public static double PolygonArea(IReadOnlyList<SurveyPoint> points, int epsg, CancellationToken token = default)
    {
        if (epsg == 4326 || points.Count is < 3 or > 2000) throw new ArgumentException("Area requires 3–2000 ordered metre-grid corners.");
        foreach (var p in points) SurveyProject.ValidatePoint(p, epsg);
        if (points.Select(p => (p.X, p.Y)).Distinct().Count() != points.Count)
            throw new ArgumentException("Repeated corners are not permitted; omit the closing duplicate.");
        for (int i = 0; i < points.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var a = points[i]; var b = points[(i + 1) % points.Count];
            for (int j = i + 1; j < points.Count; j++)
            {
                if (j == i + 1 || (i == 0 && j == points.Count - 1)) continue;
                var c = points[j]; var d = points[(j + 1) % points.Count];
                if (Intersects(a, b, c, d)) throw new ArgumentException("Polygon edges cross or touch.");
            }
        }
        double sum = 0, compensation = 0;
        var origin = points[0];
        for (int i = 1; i < points.Count - 1; i++)
        {
            double term = Cross(origin, points[i], points[i + 1]) - compensation;
            double next = sum + term; compensation = (next - sum) - term; sum = next;
        }
        double area = Math.Abs(sum) / 2;
        if (!double.IsFinite(area) || area <= 1e-12) throw new ArgumentException("Polygon is degenerate.");
        return area;
    }

    private static bool Intersects(SurveyPoint a, SurveyPoint b, SurveyPoint c, SurveyPoint d)
    {
        double x = Cross(a, b, c), y = Cross(a, b, d), z = Cross(c, d, a), w = Cross(c, d, b);
        if (Math.Sign(x) != Math.Sign(y) && Math.Sign(z) != Math.Sign(w) && x != 0 && y != 0 && z != 0 && w != 0) return true;
        static bool On(SurveyPoint p, SurveyPoint q, SurveyPoint r) =>
            r.X >= Math.Min(p.X, q.X) && r.X <= Math.Max(p.X, q.X) && r.Y >= Math.Min(p.Y, q.Y) && r.Y <= Math.Max(p.Y, q.Y);
        return (x == 0 && On(a, b, c)) || (y == 0 && On(a, b, d)) || (z == 0 && On(c, d, a)) || (w == 0 && On(c, d, b));
    }

    public static TraverseResult Bowditch(IReadOnlyList<TraverseLeg> legs, double expectedEast, double expectedNorth)
    {
        Finite(expectedEast, expectedNorth);
        if (legs.Count is < 2 or > 100_000) throw new ArgumentException("Supply at least two bounded observation legs.");
        double total = 0, east = 0, north = 0;
        var lengths = new double[legs.Count];
        for (int i = 0; i < legs.Count; i++)
        {
            var leg = legs[i]; Finite(leg.East, leg.North);
            lengths[i] = Math.Sqrt(leg.East * leg.East + leg.North * leg.North);
            if (lengths[i] == 0) throw new ArgumentException("Zero-length traverse leg.");
            total += lengths[i]; east += leg.East; north += leg.North;
        }
        east -= expectedEast; north -= expectedNorth;
        var adjusted = ImmutableArray.CreateBuilder<TraverseLeg>(legs.Count);
        for (int i = 0; i < legs.Count; i++)
            adjusted.Add(new(legs[i].East - east * lengths[i] / total, legs[i].North - north * lengths[i] / total));
        return new(total, east, north, Math.Sqrt(east * east + north * north), adjusted.MoveToImmutable());
    }

    public static LevelResult Level(double start, IReadOnlyList<LevelObservation> observations, double? knownEnd)
    {
        Finite(start); if (knownEnd.HasValue) Finite(knownEnd.Value);
        if (observations.Count is < 1 or > 100_000) throw new ArgumentException("Supply backsight/foresight pairs.");
        var levels = ImmutableArray.CreateBuilder<double>(observations.Count);
        foreach (var obs in observations)
        {
            Finite(obs.Backsight, obs.Foresight);
            if (obs.Backsight < 0 || obs.Foresight < 0) throw new ArgumentException("Staff readings must be nonnegative.");
            start += obs.Backsight - obs.Foresight; Finite(start); levels.Add(start);
        }
        double? misclosure = knownEnd.HasValue ? start - knownEnd.Value : null;
        return new(levels.MoveToImmutable(), misclosure);
    }

    public static StationResult StationOffset(SurveyPoint a, SurveyPoint b, SurveyPoint p, int epsg)
    {
        double run = Segment(a, b, epsg).DistanceMetres;
        SurveyProject.ValidatePoint(p, epsg);
        if (run == 0) throw new ArgumentException("Alignment tangent has zero length.");
        double dx = (b.X - a.X) / run, dy = (b.Y - a.Y) / run;
        double station = (p.X - a.X) * dx + (p.Y - a.Y) * dy;
        return new(station, (p.X - a.X) * dy - (p.Y - a.Y) * dx, a.X + station * dx, a.Y + station * dy);
    }

    // Single constant-radius arc from a specified tangent. Positive deflection turns right.
    public static CircularArcResult CircularArc(SurveyPoint start, int epsg, double bearingDegrees,
        double radius, double deflectionDegrees, double station)
    {
        if (epsg == 4326) throw new ArgumentException("Arc requires metre-grid coordinates.");
        SurveyProject.ValidatePoint(start, epsg);
        Finite(bearingDegrees, radius, deflectionDegrees, station);
        if (bearingDegrees < 0 || bearingDegrees >= 360 || radius <= 0 || radius > 1e9 ||
            Math.Abs(deflectionDegrees) < 0.000001 || Math.Abs(deflectionDegrees) >= 180)
            throw new ArgumentException("Use a positive radius, 0–360 bearing and a nonzero signed deflection below 180 degrees.");
        double length = radius * Math.Abs(deflectionDegrees) * Math.PI / 180;
        if (station < 0 || station > length + 1e-8) throw new ArgumentException("Station outside circular arc.");
        double k = Math.Sign(deflectionDegrees) / radius, t = bearingDegrees * Math.PI / 180;
        double delta = station * k, half = delta / 2;
        // Half-angle formulation avoids subtracting nearly equal cosines for short arcs.
        double chord = 2 * Math.Sin(half) / k;
        return new(length, start.X + chord * Math.Sin(t + half), start.Y + chord * Math.Cos(t + half),
            ((t + delta) * 180 / Math.PI % 360 + 360) % 360);
    }

    public static CurveResult VerticalCurve(double startElevation, double length, double startGradePercent, double endGradePercent, double station)
    {
        Finite(startElevation, length, startGradePercent, endGradePercent, station);
        if (length <= 0 || station < 0 || station > length || Math.Abs(startGradePercent) > 100 || Math.Abs(endGradePercent) > 100)
            throw new ArgumentException("Vertical curve inputs outside preview limits.");
        double g1 = startGradePercent / 100, g2 = endGradePercent / 100;
        double elevation = startElevation + g1 * station + (g2 - g1) * station * station / (2 * length);
        double turn = g2 == g1 ? double.NaN : -g1 * length / (g2 - g1);
        return new(elevation, (g1 + (g2 - g1) * station / length) * 100,
            double.IsFinite(turn) && turn >= 0 && turn <= length ? turn : null);
    }

    public static double TriangleElevation(SurveyPoint a, SurveyPoint b, SurveyPoint c, double x, double y, int epsg)
    {
        RequireTriangle(a, b, c, epsg); Finite(x, y);
        var p = new SurveyPoint("Q", x, y);
        double total = Cross(a, b, c);
        double u = Cross(p, b, c) / total, v = Cross(a, p, c) / total, w = 1 - u - v;
        if (Math.Min(u, Math.Min(v, w)) < -1e-10) throw new ArgumentException("Query point is outside the triangle; no extrapolation.");
        return u * a.Z!.Value + v * b.Z!.Value + w * c.Z!.Value;
    }

    private static void RequireTriangle(SurveyPoint a, SurveyPoint b, SurveyPoint c, int epsg)
    {
        if (epsg == 4326) throw new ArgumentException("Terrain requires a metre-based CRS.");
        foreach (var p in new[] { a, b, c })
        {
            SurveyProject.ValidatePoint(p, epsg);
            if (!p.Z.HasValue) throw new ArgumentException("All triangle vertices require elevations.");
        }
        if (Math.Abs(Cross(a, b, c)) <= 1e-10) throw new ArgumentException("Degenerate terrain triangle.");
    }

    // Piecewise-linear volume between one surveyed triangle and a constant design level.
    // Clip the triangle at the zero-height contour and exactly integrate each clipped triangle.
    public static EarthworkResult TriangleEarthwork(SurveyPoint a, SurveyPoint b, SurveyPoint c, double designLevel, int epsg)
    {
        RequireTriangle(a, b, c, epsg); Finite(designLevel);
        var source = new[] { (X: a.X - a.X, Y: a.Y - a.Y, H: a.Z!.Value - designLevel),
            (X: b.X - a.X, Y: b.Y - a.Y, H: b.Z!.Value - designLevel),
            (X: c.X - a.X, Y: c.Y - a.Y, H: c.Z!.Value - designLevel) };
        double Integrate(double sign)
        {
            var polygon = new List<(double X, double Y, double H)>();
            for (int i = 0; i < 3; i++)
            {
                var p = source[i]; var q = source[(i + 1) % 3];
                bool inside = sign * p.H >= 0, nextInside = sign * q.H >= 0;
                if (inside) polygon.Add(p);
                if (inside != nextInside)
                {
                    double ratio = p.H / (p.H - q.H);
                    polygon.Add((p.X + ratio * (q.X - p.X), p.Y + ratio * (q.Y - p.Y), 0));
                }
            }
            double volume = 0;
            for (int i = 1; i + 1 < polygon.Count; i++)
            {
                var p = polygon[0]; var q = polygon[i]; var r = polygon[i + 1];
                double area = Math.Abs((q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X)) / 2;
                volume += area * sign * (p.H + q.H + r.H) / 3;
            }
            return volume;
        }
        double cut = Integrate(1), fill = Integrate(-1);
        return new(Math.Abs(Cross(a,b,c)) / 2, cut, fill, cut - fill);
    }
}
