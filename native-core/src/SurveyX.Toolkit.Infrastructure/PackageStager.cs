using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Opt-in streaming download and isolated staging only. No installer, executable
/// extension, signature trust decision, or automatic update is exposed by this class.</summary>
public sealed class PackageStager : IDisposable
{
    private readonly string _root;
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _admission = new(1, 1);
    public PackageStager(string root, HttpMessageHandler handler, TimeProvider? clock = null)
    {
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("Absolute preview staging root required.", nameof(root));
        _root = Path.GetFullPath(root);
        _http = new HttpClient(handler, disposeHandler:true) { Timeout = Timeout.InfiniteTimeSpan };
        _clock = clock ?? TimeProvider.System;
    }

    public static PackageStager CreateProduction(string root) => new(root, new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(10), MaxResponseHeadersLength = 32, MaxConnectionsPerServer = 2
    });

    public async Task<PackageStageResult> StageAsync(ReleaseSnapshot snapshot, string toolId,
        IProgress<PackageStageProgress>? progress, CancellationToken token)
    {
        if (token.IsCancellationRequested) return Fail(PackageStageFailure.Cancelled);
        if (!PackageReleasePolicy.IsFresh(snapshot, _clock.GetUtcNow())) return Fail(PackageStageFailure.StaleRelease);
        var release = snapshot.Catalog.Tools.FirstOrDefault(t => t.ToolId == toolId);
        if (release?.Availability != ReleaseAvailability.Available || release.Artifact is not { } artifact ||
            artifact.ToolId != release.ToolId || artifact.Version != release.Version || !PackageReleasePolicy.IsAllowed(artifact))
            return Fail(PackageStageFailure.InvalidRelease);
        if (!_admission.Wait(0)) return Fail(PackageStageFailure.Busy);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));
        string? staging = null;
        bool owned = false, published = false;
        try
        {
            if (!LocalPreferenceRules.SafePath(_root)) return Fail(PackageStageFailure.StorageUnavailable);
            Directory.CreateDirectory(_root);
            if (!LocalPreferenceRules.SafePath(_root) || Directory.EnumerateFileSystemEntries(_root).Take(12).Count() >= 12)
                return Fail(PackageStageFailure.StorageUnavailable);
            // Six 512 MiB assets could be large; enforce a 2 GiB retained staging quota
            // by reserving the worst-case next download. Do not silently delete files.
            long retained = 0;
            foreach (var dir in Directory.EnumerateDirectories(_root).Take(12))
            {
                if (!LocalPreferenceRules.SafePath(dir)) return Fail(PackageStageFailure.StorageUnavailable);
                string retainedFile = Path.Combine(dir, "package.verified");
                if (!LocalPreferenceRules.SafePath(retainedFile)) return Fail(PackageStageFailure.StorageUnavailable);
                if (File.Exists(retainedFile)) retained += new FileInfo(retainedFile).Length;
                string partial = Path.Combine(dir, "package.part");
                if (!LocalPreferenceRules.SafePath(partial)) return Fail(PackageStageFailure.StorageUnavailable);
                if (File.Exists(partial)) retained += new FileInfo(partial).Length;
            }
            long max = PackageReleasePolicy.MaxBytes(artifact.Kind);
            if (retained > 2L * 1024 * 1024 * 1024 - max) return Fail(PackageStageFailure.StorageUnavailable);
            string id = Guid.NewGuid().ToString("N");
            staging = Path.Combine(_root, "stage-" + id);
            if (Directory.Exists(staging) || !LocalPreferenceRules.SafePath(staging)) return Fail(PackageStageFailure.StorageUnavailable);
            Directory.CreateDirectory(staging);
            owned = true;
            string partialPath = Path.Combine(staging, "package.part");
            string verifiedPath = Path.Combine(staging, "package.verified");
            Uri current = artifact.Url;
            long received = 0;
            for (int hop = 0; ; hop++)
            {
                deadline.Token.ThrowIfCancellationRequested();
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.UserAgent.ParseAdd("SurveyX-Toolkit-Native/0.7-preview");
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    var target = response.Headers.Location;
                    if (hop != 0 || response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect) ||
                        target is null || !PackageReleasePolicy.IsAllowedRedirect(artifact, target))
                        return Fail(PackageStageFailure.RedirectBlocked);
                    current = target;
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentEncoding.Any(e => e != "identity"))
                    return Fail(PackageStageFailure.Network);
                long? headerLength = response.Content.Headers.ContentLength;
                if (headerLength is <= 0 || headerLength > max) return Fail(PackageStageFailure.TooLarge);
                if (artifact.Bytes is long size && headerLength is long header && size != header)
                    return Fail(PackageStageFailure.SizeMismatch);
                long? expected = artifact.Bytes ?? headerLength;
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var input = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false))
                await using (var output = new FileStream(partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true))
                {
                    byte[] buffer = new byte[128 * 1024];
                    long lastReport = 0;
                    progress?.Report(new(PackageStageState.Downloading, 0, expected));
                    while (true)
                    {
                        int n = await input.ReadAsync(buffer, deadline.Token).ConfigureAwait(false);
                        if (n == 0) break;
                        received += n;
                        if (received > max) return Fail(PackageStageFailure.TooLarge);
                        if (expected is long limit && received > limit) return Fail(PackageStageFailure.SizeMismatch);
                        sha.AppendData(buffer, 0, n);
                        await output.WriteAsync(buffer.AsMemory(0,n), deadline.Token).ConfigureAwait(false);
                        if (received - lastReport >= 1024 * 1024)
                        { progress?.Report(new(PackageStageState.Downloading, received, expected)); lastReport = received; }
                    }
                    await output.FlushAsync(deadline.Token).ConfigureAwait(false);
                    output.Flush(flushToDisk:true);
                }
                if (received == 0 || (expected is long expectedLength && received != expectedLength))
                    return Fail(PackageStageFailure.SizeMismatch);
                progress?.Report(new(PackageStageState.Verifying, received, expected));
                if (!CryptographicOperations.FixedTimeEquals(sha.GetHashAndReset(), Convert.FromHexString(artifact.Sha256)))
                    return Fail(PackageStageFailure.HashMismatch);
                break;
            }
            deadline.Token.ThrowIfCancellationRequested();
            if (artifact.Kind == PackageKind.RoadProArchive)
            {
                progress?.Report(new(PackageStageState.InspectingArchive, received, received));
                try
                {
                    string archive = Path.Combine(staging, "Archive");
                    await RoadProArchiveInspector.InspectAsync(partialPath, archive, deadline.Token).ConfigureAwait(false);
                    if (RoadProIntegration.ReadPluginVersion(Path.Combine(archive, "RoadPro.lsp.staged")) != artifact.Version)
                        return Fail(PackageStageFailure.InvalidArchive);
                    string manifest = RoadProIntegration.CreateManifest(artifact.Version);
                    await File.WriteAllTextAsync(Path.Combine(staging, "PackageContents.xml.staged"), manifest, deadline.Token).ConfigureAwait(false);
                }
                catch (InvalidDataException) { return Fail(PackageStageFailure.InvalidArchive); }
                catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { return Fail(PackageStageFailure.InvalidArchive); }
                catch (NotSupportedException) { return Fail(PackageStageFailure.InvalidArchive); }
            }
            else
            {
                // Reject accidental HTML/JSON/download errors despite a supplied matching hash.
                using var file = File.OpenRead(partialPath);
                if (file.Length < 64) return Fail(PackageStageFailure.InvalidRelease);
                byte[] header = new byte[64];
                file.ReadExactly(header);
                int offset = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(60));
                if (header[0] != 'M' || header[1] != 'Z' || offset < 64 || offset > 1024 * 1024 || offset > file.Length - 4)
                    return Fail(PackageStageFailure.InvalidRelease);
                file.Position = offset;
                byte[] signature = new byte[4];
                file.ReadExactly(signature);
                if (!signature.AsSpan().SequenceEqual("PE\0\0"u8)) return Fail(PackageStageFailure.InvalidRelease);
            }
            deadline.Token.ThrowIfCancellationRequested();
            File.Move(partialPath, verifiedPath, overwrite:false);
            var receipt = new StagedPackage(artifact.ToolId, artifact.Version, artifact.Kind, received,
                artifact.Sha256, id, artifact.Kind == PackageKind.RoadProArchive);
            using (var file = new FileStream(Path.Combine(staging, "receipt.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { JsonSerializer.Serialize(file, receipt); file.Flush(flushToDisk:true); }
            published = true;
            progress?.Report(new(PackageStageState.Staged, received, received));
            return new PackageStageResult.Success(receipt);
        }
        catch (OperationCanceledException) { return Fail(token.IsCancellationRequested ? PackageStageFailure.Cancelled : PackageStageFailure.TimedOut); }
        catch (HttpRequestException) { return Fail(PackageStageFailure.Network); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        { return Fail(PackageStageFailure.StorageUnavailable); }
        finally
        {
            if (owned && !published && staging is not null)
            {
                try { if (LocalPreferenceRules.SafePath(staging)) Directory.Delete(staging, recursive:true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
            _admission.Release();
        }
    }
    private static PackageStageResult Fail(PackageStageFailure code) => new PackageStageResult.Failure(code);
    public void Dispose() { _http.Dispose(); _admission.Dispose(); }
}
