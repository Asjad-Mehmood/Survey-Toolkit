using System.Text;
using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class RoadProIntegrationTests
{
    [Fact]
    public void CadSeriesAndManifestConservativelyMatchLegacyBundle()
    {
        Assert.Equal(CadCompatibility.TooOld, RoadProIntegration.Compatibility("R19.0", "AutoCAD 2013"));
        Assert.Equal(CadCompatibility.SupportedSeries, RoadProIntegration.Compatibility("R19.1", "AutoCAD 2014"));
        Assert.Equal(CadCompatibility.SupportedSeries, RoadProIntegration.Compatibility("R25.1", "Autodesk Civil 3D 2026"));
        Assert.Equal(CadCompatibility.UnsupportedEdition, RoadProIntegration.Compatibility("R25.1", "AutoCAD LT 2026"));
        Assert.Equal(CadCompatibility.Unknown, RoadProIntegration.Compatibility("R25.1", "Unidentified product"));
        string manifest = RoadProIntegration.CreateManifest("3.7.1");
        using var valid = new MemoryStream(Encoding.UTF8.GetBytes(manifest));
        Assert.True(RoadProIntegration.IsExpectedManifest(valid, "3.7.1"));
        using var wrong = new MemoryStream(Encoding.UTF8.GetBytes(manifest.Replace("./Contents/RoadPro.lsp", "../other.lsp")));
        Assert.False(RoadProIntegration.IsExpectedManifest(wrong, "3.7.1"));
        using var mismatch = new MemoryStream(Encoding.UTF8.GetBytes(manifest));
        Assert.False(RoadProIntegration.IsExpectedManifest(mismatch, "3.7.2"));
    }

    [Fact]
    public void PublicReferenceMayDescribeOnlyReviewedCommandTokens()
    {
        var good = Encoding.UTF8.GetBytes("""{"schema":1,"version":"3.7.1","commands":[{"short":"RDP","full":"ROADPRO","text":"Build a road"},{"short":"SHELL","full":"SHELL","text":"Execute"},{"short":"—","full":"ROADPRORESET","text":"Reset"}]}""");
        var reference = Assert.IsType<RoadProReference>(RoadProIntegration.Parse(good));
        Assert.Equal(2, reference.Commands.Length);
        Assert.Equal("RDP", reference.Commands[0].Shortcut);
        Assert.True(RoadProIntegration.IsMaintenance(reference.Commands[1]));
        var bad = Encoding.UTF8.GetBytes("""{"schema":1,"version":"3.7.1","commands":[{"short":"SHELL","full":"ROADPRO","text":"Untrusted"}]}""");
        Assert.Null(RoadProIntegration.Parse(bad));
    }
}
