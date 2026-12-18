using System.Text.Json;
using SurveyX.Engine.Core;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using SurveyX.Toolkit.Presentation;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class GeometryTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, 4, 5)]
    // The Phase 01 synthetic UTM grid uses 2.5 m spacing.
    [InlineData(2.5, 0, 2.5)]
    [InlineData(0, 2.5, 2.5)]
    public void ProjectedGridDistance(double dx, double dy, double expected)
    {
        var a = new ProjectedPoint(400000, 3700000, 32643);
        var b = new ProjectedPoint(400000 + dx, 3700000 + dy, 32643);
        var result = Assert.IsType<EngineResult<Length>.Success>(
            PlanarGeometry.Distance(a, b, TestContext.Current.CancellationToken));
        Assert.Equal(expected, result.Value.Metres, 9);
        Assert.Contains(EngineWarning.AssumedProjectedCrs, result.Warnings);
    }

    [Fact]
    public void RejectsMixedCrs()
    {
        var a = new ProjectedPoint(1, 2, 32643);
        var b = new ProjectedPoint(1, 2, 32644);
        var result = Assert.IsType<EngineResult<Length>.Failure>(
            PlanarGeometry.Distance(a, b, TestContext.Current.CancellationToken));
        Assert.Equal(EngineError.IncompatibleCrs, result.Code);
    }

    [Fact]
    public void RejectsOverflow()
    {
        var a = new ProjectedPoint(-double.MaxValue, 0, 32643);
        var b = new ProjectedPoint(double.MaxValue, 0, 32643);
        var result = Assert.IsType<EngineResult<Length>.Failure>(
            PlanarGeometry.Distance(a, b, TestContext.Current.CancellationToken));
        Assert.Equal(EngineError.NumericOverflow, result.Code);
    }

    [Fact]
    public void DoesNotOverflowIntermediateSquaring()
    {
        var a = new ProjectedPoint(0, 0, 32643);
        var b = new ProjectedPoint(3e200, 4e200, 32643);
        var result = Assert.IsType<EngineResult<Length>.Success>(
            PlanarGeometry.Distance(a, b, TestContext.Current.CancellationToken));
        Assert.Equal(5, result.Value.Metres / 1e200, 12);
    }

    [Fact]
    public void UnitsAndInvalidInput()
    {
        Assert.Equal(0.3048, Length.FromInternationalFeet(1).Metres, 12);
        Assert.Equal(1, Length.FromMetres(0.3048).InternationalFeet, 12);
        Assert.Equal(Math.PI, Angle.FromDegrees(180).Radians, 12);
        Assert.Throws<ArgumentOutOfRangeException>(() => Length.FromMetres(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => Angle.FromRadians(double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProjectedPoint(0, 0, 0));
        Assert.Throws<OverflowException>(() => Length.FromMetres(double.MaxValue).InternationalFeet);
    }

    [Fact]
    public void CancellationStopsCalculation()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var p = new ProjectedPoint(0, 0, 32643);
        Assert.Throws<OperationCanceledException>(() => PlanarGeometry.Distance(p, p, stop.Token));
    }

    [Fact]
    public void EngineHasNoPlatformOrToolkitDependency()
    {
        var names = typeof(PlanarGeometry).Assembly.GetReferencedAssemblies().Select(a => a.Name!);
        Assert.All(names, name => Assert.True(name.StartsWith("System", StringComparison.Ordinal),
            $"Unexpected dependency: {name}"));
    }
}

public sealed class CatalogTests
{
    private static readonly DateTimeOffset FixedTime = new(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => FixedTime;
    }
    private sealed class FailingReadiness : IModuleReadiness
    {
        public ValueTask<ModuleAvailability> GetAvailabilityAsync(ModuleDescriptor module,
            CancellationToken cancellationToken) => throw new IOException("sensitive internal detail");
    }

    [Fact]
    public void CatalogKeepsLegacyIdentifiersAndUniqueRoutes()
    {
        string[] expected = ["excel-to-kml", "traverse", "slope", "auto-draft", "folder-manager", "roadpro"];
        Assert.Equal(expected, ModuleCatalog.BuiltIn.Select(x => x.Id).ToArray());
        Assert.Equal(6, ModuleCatalog.BuiltIn.Select(x => x.EntryRoute).Distinct().Count());
        Assert.All(ModuleCatalog.BuiltIn, x => Assert.Equal(1, x.SettingsSchemaVersion));
    }

    [Fact]
    public async Task ViewModelUsesMocksAndStructuredEvents()
    {
        using var output = new StringWriter();
        var model = new HomeViewModel(new ReadCatalog(new PreviewModuleReadiness(), new FixedClock(),
            new JsonLinesEventSink(output)));
        await model.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.False(model.IsLoading);
        Assert.Null(model.Error);
        Assert.Equal(6, model.Modules.Length);
        Assert.All(model.Modules, x => Assert.Equal(ModuleAvailability.Unknown, x.Availability));
        string[] lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        using var json = JsonDocument.Parse(lines[1]);
        Assert.Equal("CatalogReady", json.RootElement.GetProperty("code").GetString());
        Assert.Equal(FixedTime, json.RootElement.GetProperty("timestamp").GetDateTimeOffset());
    }

    [Fact]
    public async Task ViewModelDoesNotExposeRawErrors()
    {
        using var output = new StringWriter();
        var model = new HomeViewModel(new ReadCatalog(new FailingReadiness(), new FixedClock(),
            new JsonLinesEventSink(output)));
        await model.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.False(model.IsLoading);
        Assert.NotNull(model.Error);
        Assert.DoesNotContain("sensitive internal detail", model.Error!);
        Assert.Contains("CatalogUnavailable", output.ToString());
        Assert.DoesNotContain("sensitive internal detail", output.ToString());
    }

    [Fact]
    public async Task CancelledRefreshIsNotAnErrorOrPartialResult()
    {
        using var output = new StringWriter();
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var model = new HomeViewModel(new ReadCatalog(new PreviewModuleReadiness(), new FixedClock(),
            new JsonLinesEventSink(output)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.RefreshAsync(stop.Token));
        Assert.False(model.IsLoading);
        Assert.Null(model.Error);
        Assert.Empty(model.Modules);
    }

    [Fact]
    public async Task MockAccountDoesNotGrantAccessAndSettingsAreIsolated()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(AccountAccess.Unknown, (await new PreviewAccountStatus().GetStatusAsync(ct)).Access);
        var first = new PreviewSettingsStore();
        var second = new PreviewSettingsStore();
        await first.WriteAsync(new(ThemePreference.Dark, true), ct);
        Assert.Equal(ThemePreference.Dark, (await first.ReadAsync(ct)).Theme);
        Assert.Equal(ToolkitSettings.Default, await second.ReadAsync(ct));
    }
}
