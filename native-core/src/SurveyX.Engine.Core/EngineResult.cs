using System.Collections.Immutable;

namespace SurveyX.Engine.Core;

public enum EngineError { InvalidInput, IncompatibleCrs, DegenerateGeometry, NumericOverflow }
public enum EngineWarning { AssumedProjectedCrs, PrecisionLoss }

/// <summary>Discriminated result: failure has no numerical output; warnings are immutable.</summary>
public abstract record EngineResult<T>(ImmutableArray<EngineWarning> Warnings)
{
    public sealed record Success(T Value, ImmutableArray<EngineWarning> Diagnostics)
        : EngineResult<T>(Diagnostics);
    public sealed record Failure(EngineError Code, ImmutableArray<EngineWarning> Diagnostics)
        : EngineResult<T>(Diagnostics);
}

/// <summary>Bootstrap planar geometry; not a geodetic or certified survey engine.</summary>
public static class PlanarGeometry
{
    public static EngineResult<Length> Distance(ProjectedPoint from, ProjectedPoint to,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var warnings = ImmutableArray.Create(EngineWarning.AssumedProjectedCrs);
        if (from.EpsgCode != to.EpsgCode)
            return new EngineResult<Length>.Failure(EngineError.IncompatibleCrs, warnings);
        double dx = to.EastingMetres - from.EastingMetres;
        double dy = to.NorthingMetres - from.NorthingMetres;
        if (!double.IsFinite(dx) || !double.IsFinite(dy))
            return new EngineResult<Length>.Failure(EngineError.NumericOverflow, warnings);
        // Scale before squaring to avoid intermediate overflow/underflow.
        double a = Math.Max(Math.Abs(dx), Math.Abs(dy));
        double b = Math.Min(Math.Abs(dx), Math.Abs(dy));
        double distance = a == 0 ? 0 : a * Math.Sqrt(1 + (b / a) * (b / a));
        if (!double.IsFinite(distance))
            return new EngineResult<Length>.Failure(EngineError.NumericOverflow, warnings);
        return new EngineResult<Length>.Success(Length.FromMetres(distance), warnings);
    }
}
