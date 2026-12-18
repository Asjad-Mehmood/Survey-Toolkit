namespace SurveyX.Engine.Core;

/// <summary>Exact conversion constants for international units only. No CRS conversion.</summary>
public readonly record struct Length
{
    public double Metres { get; }

    private Length(double metres)
    {
        if (!double.IsFinite(metres))
            throw new ArgumentOutOfRangeException(nameof(metres), "Length must be finite.");
        Metres = metres;
    }

    public static Length FromMetres(double metres) => new(metres);
    public static Length FromInternationalFeet(double feet) => new(feet * 0.3048);
    public double InternationalFeet
    {
        get
        {
            double value = Metres / 0.3048;
            return double.IsFinite(value) ? value : throw new OverflowException("Length conversion overflowed.");
        }
    }
}

public readonly record struct Angle
{
    public double Radians { get; }

    private Angle(double radians)
    {
        if (!double.IsFinite(radians))
            throw new ArgumentOutOfRangeException(nameof(radians), "Angle must be finite.");
        Radians = radians;
    }

    public static Angle FromRadians(double radians) => new(radians);
    public static Angle FromDegrees(double degrees) => new(degrees * (Math.PI / 180));
    public double Degrees
    {
        get
        {
            double value = Radians * (180 / Math.PI);
            return double.IsFinite(value) ? value : throw new OverflowException("Angle conversion overflowed.");
        }
    }
}

/// <summary>A projected horizontal coordinate in metres. EPSG is an explicit caller assertion,
/// not verified against a CRS database. Geographic lon/lat must not use this type.</summary>
public sealed record ProjectedPoint
{
    public double EastingMetres { get; }
    public double NorthingMetres { get; }
    public int EpsgCode { get; }

    public ProjectedPoint(double eastingMetres, double northingMetres, int epsgCode)
    {
        if (!double.IsFinite(eastingMetres)) throw new ArgumentOutOfRangeException(nameof(eastingMetres));
        if (!double.IsFinite(northingMetres)) throw new ArgumentOutOfRangeException(nameof(northingMetres));
        if (epsgCode <= 0) throw new ArgumentOutOfRangeException(nameof(epsgCode));
        EastingMetres = eastingMetres;
        NorthingMetres = northingMetres;
        EpsgCode = epsgCode;
    }
}
