using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class ToolInventoryTests
{
    private sealed class Fixture : IToolInventorySource
    {
        public Dictionary<string, RegistrationScan> Registrations { get; } = new();
        public Dictionary<string, FileScan> Exes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Probed { get; } = [];
        public LegacyToolScan Legacy { get; set; } = new(false, null, false);
        public LegacyToolScan Road { get; set; } = new(false, null, false);
        public AutoCadEvidence Cad { get; set; } = AutoCadEvidence.NotFound;
        public RegistrationScan ReadRegistrations(string key) => Registrations.GetValueOrDefault(key, new([], false));
        public FileScan ReadExecutable(string folder, string exe)
        {
            string path = folder + "\\" + exe;
            Probed.Add(path);
            return Exes.GetValueOrDefault(path, new(false, null, false));
        }
        public LegacyToolScan ReadLegacyFolderManager() => Legacy;
        public LegacyToolScan ReadRoadPro() => Road;
        public AutoCadEvidence ReadAutoCadEvidence() => Cad;
    }

    private static ToolInstallation Get(Fixture source, string id) => new ReadOnlyToolInventory(source).Scan(TestContext.Current.CancellationToken).Single(x => x.ToolId == id);

    [Fact]
    public void DetectsHistoricalExeAndDeduplicatesRegistryViews()
    {
        var f = new Fixture();
        f.Registrations["ExcelToKMLPro"] = new([new("4.4.0", @"""C:\Tools\Excel"""), new("4.4", @"C:\Tools\Excel")], false);
        f.Exes[@"C:\Tools\Excel\ExcelToKMLPro.exe"] = new(true, "4.4.0.0", false);
        var item = Get(f, "excel-to-kml");
        Assert.Equal(ToolInstallState.Detected, item.State);
        Assert.Equal("4.4.0.0", item.ExecutableVersion);
        Assert.False(item.VersionMismatch);
    }

    [Fact]
    public void StaleRegistrationIsNotDetectedAndMalformedFolderNeverProbed()
    {
        var f = new Fixture();
        f.Registrations["TraversePro"] = new([new("2.1", @"\\server\share"), new("2.1", @"C:\Tools\..\Other")], false);
        var item = Get(f, "traverse");
        Assert.Equal(ToolInstallState.RegisteredOnly, item.State);
        Assert.True(item.ScanIncomplete);
        Assert.Empty(f.Probed);
    }

    [Fact]
    public void DifferentLocationsAreConflictingAndVersionsAreEvidenceOnly()
    {
        var f = new Fixture();
        f.Registrations["SlopeCalculator"] = new([new("1.0", @"C:\A"), new("1.0", @"D:\B")], false);
        f.Exes[@"C:\A\SlopeCalculator.exe"] = new(true, "1.0", false);
        f.Exes[@"D:\B\SlopeCalculator.exe"] = new(true, "1.0", false);
        Assert.Equal(ToolInstallState.Conflicting, Get(f, "slope").State);
        f.Exes.Remove(@"D:\B\SlopeCalculator.exe");
        f.Exes[@"C:\A\SlopeCalculator.exe"] = new(true, "1.1", false);
        Assert.True(Get(f, "slope").VersionMismatch);
    }

    [Fact]
    public void LegacyBundleAndUnknownRegistryEvidenceAreSeparate()
    {
        var f = new Fixture { Legacy = new(true, "6.2", false), Road = new(true, "3.4", false), Cad = AutoCadEvidence.RegistryPresent };
        f.Registrations["AutoDraft"] = new([], true);
        Assert.Equal(ToolInstallState.LegacyCopy, Get(f, "folder-manager").State);
        Assert.Equal("6.2", Get(f, "folder-manager").ExecutableVersion);
        Assert.Equal(ToolInstallState.Unknown, Get(f, "auto-draft").State);
        var road = Get(f, "roadpro");
        Assert.Equal(ToolInstallState.Detected, road.State);
        Assert.Equal(AutoCadEvidence.RegistryPresent, road.AutoCad);
        Assert.Equal(6, new ReadOnlyToolInventory(f).Scan(TestContext.Current.CancellationToken).Length);
    }

    [Theory]
    [InlineData("v1.2")]
    [InlineData("1.2-beta")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1..2")]
    [InlineData("1 2")]
    public void InvalidVersionIsNotInvented(string value) => Assert.Null(ReadOnlyToolInventory.VersionText(value));
}
