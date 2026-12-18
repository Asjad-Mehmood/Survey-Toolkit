using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class PackagePipelineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "surveyx-package-" + Guid.NewGuid().ToString("N"));
    private readonly DateTimeOffset _now = new(2026,12,18,0,0,0,TimeSpan.Zero);
    private const string InstallerUrl = "https://github.com/Asjad-Mehmood/kml-convertor/releases/download/v4.4.3/ExcelToKML-Setup.exe";
    private const string Cdn = "https://release-assets.githubusercontent.com/github-production-release-asset/1234/05fe42b5-6dd3-4d1c-a82e-c23872db23e4?token=fixture";
    private const string RoadUrl = "https://www.surveyxdigital.com/roadpro/RoadPro.zip";
    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> reply) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests++;
            return Task.FromResult(reply(request));
        }
    }
    private sealed class Transport(WebsiteReply reply) : IWebsiteTransport
    {
        public Task<WebsiteReply> SendAsync(WebsiteOperation operation, JsonElement? body = null,
            string? bearerToken = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal(WebsiteOperation.Feed, operation);
            Assert.Null(bearerToken);
            return Task.FromResult(reply);
        }
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static byte[] FakePe()
    {
        byte[] data = new byte[128];
        data[0] = (byte)'M'; data[1] = (byte)'Z'; data[60] = 64; data[64] = (byte)'P'; data[65] = (byte)'E';
        return data;
    }
    private byte[] Feed(byte[] bytes, bool road = false, string? url = null, string? hash = null)
    {
        string id = road ? "roadpro" : "excel-to-kml";
        string version = road ? "3.7.1" : "4.4.3";
        string file = road ? "RoadPro.zip" : "ExcelToKML-Setup.exe";
        return JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, generated = _now, tools = new[]
        {
            new { id, version, download = new { url = url ?? (road ? RoadUrl : InstallerUrl), file, size=bytes.Length, sha256=hash ?? Hash(bytes) },
                install = new { registryKey = "untrusted", quietArgs = new[] { "/UNTRUSTED" } } }
        }});
    }
    private ReleaseSnapshot Snapshot(byte[] bytes, bool road = false, string? url = null, string? hash = null)
    {
        var catalog = Assert.IsType<ProtocolResult<ReleaseCatalog>.Success>(PackageReleasePolicy.Parse(Feed(bytes, road, url, hash), _now)).Value;
        return new(_now, catalog, false);
    }

    [Fact]
    public async Task ValidatedFeedCacheCannotAuthorizeDownloadsAndUnsafeSourcesBlocked()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = FakePe();
        var cache = new PackageFeedCache(Path.Combine(_root,"cache"), new Clock(_now));
        var fresh = Assert.IsType<ProtocolResult<ReleaseSnapshot>.Success>(
            await cache.RefreshAsync(new Transport(WebsiteReply.Response(200, Feed(bytes))), token)).Value;
        Assert.Equal(6, fresh.Catalog.Tools.Length);
        Assert.True(PackageReleasePolicy.IsFresh(fresh, _now));
        var offline = Assert.IsType<ProtocolResult<ReleaseSnapshot>.Success>(
            await cache.RefreshAsync(new Transport(WebsiteReply.Failed(ProtocolFailure.NetworkUnavailable)), token)).Value;
        Assert.True(offline.FromCache);
        Assert.False(PackageReleasePolicy.IsFresh(offline, _now));
        Assert.DoesNotContain("UNTRUSTED", File.ReadAllText(Path.Combine(_root,"cache","release-catalog.json")));
        foreach (string malicious in new[] { InstallerUrl.Replace("kml-convertor", "other-repo"), InstallerUrl + "?extra=1",
            InstallerUrl.Replace("github.com", "github.com.evil.invalid"), InstallerUrl.Replace("github.com", "github.com:443"),
            InstallerUrl.Replace("v4.4.3", "v4.4.2"), InstallerUrl.Replace("releases/", "a/../releases/") })
            Assert.Equal(ReleaseAvailability.Blocked, Snapshot(bytes, url: malicious).Catalog.Tools.Single(t => t.ToolId == "excel-to-kml").Availability);
    }

    [Fact]
    public async Task StreamingHashAndAllowedRedirectProduceOnlyInertStage()
    {
        var token = TestContext.Current.CancellationToken;
        byte[] bytes = FakePe();
        using var handler = new Handler(request =>
        {
            if (request.RequestUri?.OriginalString == InstallerUrl)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(Cdn);
                return redirect;
            }
            Assert.Equal(Cdn, request.RequestUri?.OriginalString);
            Assert.Null(request.Headers.Authorization);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        });
        using var stager = new PackageStager(_root, handler, new Clock(_now));
        var result = Assert.IsType<PackageStageResult.Success>(await stager.StageAsync(Snapshot(bytes),"excel-to-kml",null,token));
        Assert.Equal(2, handler.Requests);
        Assert.Equal(Hash(bytes), result.Package.Sha256);
        string folder = Path.Combine(_root,"stage-" + result.Package.StageId);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(folder,"package.verified")));
        Assert.Empty(Directory.EnumerateFiles(folder,"*.exe"));
    }

    [Fact]
    public async Task BadHashRedirectAndCachedReleaseCannotStage()
    {
        var token = TestContext.Current.CancellationToken;
        byte[] bytes = FakePe();
        using var hashHandler = new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        using var hashStager = new PackageStager(_root,hashHandler,new Clock(_now));
        var bad = Assert.IsType<PackageStageResult.Failure>(await hashStager.StageAsync(Snapshot(bytes,hash:new string('0',64)), "excel-to-kml",null,token));
        Assert.Equal(PackageStageFailure.HashMismatch,bad.Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
        using var redirectHandler = new Handler(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("https://release-assets.githubusercontent.com.evil.invalid/file");
            return r;
        });
        using var redirectStager = new PackageStager(_root,redirectHandler,new Clock(_now));
        var result = Assert.IsType<PackageStageResult.Failure>(await redirectStager.StageAsync(Snapshot(bytes),"excel-to-kml",null,token));
        Assert.Equal(PackageStageFailure.RedirectBlocked,result.Code);
        Assert.Equal(1,redirectHandler.Requests);
        result = Assert.IsType<PackageStageResult.Failure>(await redirectStager.StageAsync(Snapshot(bytes) with { FromCache = true },"excel-to-kml",null,token));
        Assert.Equal(PackageStageFailure.StaleRelease,result.Code);
        Assert.Equal(1,redirectHandler.Requests);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    private static byte[] Zip(string? unsafeName = null)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create,leaveOpen:true))
        {
            foreach (string name in new[] { "RoadPro.lsp","RP_PAVER.pat","README.txt" }.Concat(unsafeName is null ? [] : new[] { unsafeName }))
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(name == "RoadPro.lsp" ? ";;; Version : 3.7.1\nSynthetic fixture text"u8 : "Synthetic fixture text"u8);
            }
        }
        return stream.ToArray();
    }

    [Fact]
    public async Task RoadProArchiveStagesExpectedFilesAndRejectsTraversalAndDuplicate()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Zip();
        using var handler = new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        using var stager = new PackageStager(_root,handler,new Clock(_now));
        var ok = Assert.IsType<PackageStageResult.Success>(await stager.StageAsync(Snapshot(bytes,true),"roadpro",null,token));
        Assert.True(ok.Package.ArchiveInspected);
        Assert.Equal(3, Directory.EnumerateFiles(Path.Combine(_root,"stage-" + ok.Package.StageId,"Archive"),"*.staged").Count());
        foreach (string invalid in new[] { "../outside.txt", "RoadPro.lsp" })
        {
            byte[] suspicious = Zip(invalid);
            using var badHandler = new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(suspicious) });
            using var badStager = new PackageStager(_root,badHandler,new Clock(_now));
            var failure = Assert.IsType<PackageStageResult.Failure>(await badStager.StageAsync(Snapshot(suspicious,true),"roadpro",null,token));
            Assert.Equal(PackageStageFailure.InvalidArchive,failure.Code);
        }
        Assert.Single(Directory.EnumerateDirectories(_root));
    }

    [Fact]
    public void VersionComparisonDistinguishesUpdatesFromAmbiguousInstallations()
    {
        var release = Snapshot(FakePe()).Catalog.Tools.Single(t => t.ToolId == "excel-to-kml");
        var installed = new ToolInstallation("excel-to-kml",ToolInstallState.Detected,"4.4.0","4.4",false,false);
        Assert.Equal(ReleaseComparison.UpdateAvailable,PackageReleasePolicy.Compare(installed,release));
        Assert.Equal(ReleaseComparison.ReviewRequired,PackageReleasePolicy.Compare(installed with { VersionMismatch = true },release));
        Assert.Equal(ReleaseComparison.UpToDate,PackageReleasePolicy.Compare(installed with { ExecutableVersion = "4.4.3.0" },release));
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root,recursive:true); }
}
