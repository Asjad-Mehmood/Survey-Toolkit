using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Atomic, bounded cache of strictly validated display data only.
/// Cached metadata is never allowed to authorize package staging.</summary>
public sealed class PackageFeedCache
{
    private readonly string _root;
    private readonly TimeProvider _clock;
    private string CachePath => Path.Combine(_root, "release-catalog.json");
    private const int MaxCacheBytes = 64 * 1024;
    public PackageFeedCache(string root, TimeProvider? clock = null)
    {
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("Absolute preview cache directory required.", nameof(root));
        _root = Path.GetFullPath(root);
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<ProtocolResult<ReleaseSnapshot>> RefreshAsync(IWebsiteTransport transport, CancellationToken ct)
    {
        var response = await transport.SendAsync(WebsiteOperation.Feed, cancellationToken: ct).ConfigureAwait(false);
        if (response.StatusCode == 200 && response.Failure is null)
        {
            var catalog = PackageReleasePolicy.Parse(response.Json, _clock.GetUtcNow());
            if (catalog is ProtocolResult<ReleaseCatalog>.Success success)
            {
                var snapshot = new ReleaseSnapshot(_clock.GetUtcNow(), success.Value, false);
                TrySave(snapshot);
                return new ProtocolResult<ReleaseSnapshot>.Success(snapshot);
            }
            return Read();
        }
        return Read();
    }

    public ProtocolResult<ReleaseSnapshot> Read()
    {
        try
        {
            if (!LocalPreferenceRules.SafePath(CachePath) || !File.Exists(CachePath)) return Failed();
            using var stream = new FileStream(CachePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > MaxCacheBytes) return Failed();
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) return Failed();
            var stored = JsonSerializer.Deserialize<ReleaseSnapshot>(bytes);
            if (stored is null || stored.Catalog is null || stored.Catalog.Tools.IsDefault ||
                stored.Catalog.Tools.Length != 6 || stored.ReceivedAt > _clock.GetUtcNow().AddMinutes(5) ||
                stored.Catalog.GeneratedAt > stored.ReceivedAt.AddMinutes(5) ||
                _clock.GetUtcNow() - stored.ReceivedAt > TimeSpan.FromDays(30)) return Failed();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tool in stored.Catalog.Tools)
            {
                if (tool is null || !LocalPreferenceRules.ToolIds.Contains(tool.ToolId) || !seen.Add(tool.ToolId) ||
                    !Enum.IsDefined(tool.Availability) || (tool.Version is not null && ReadOnlyToolInventory.VersionText(tool.Version) != tool.Version) ||
                    (tool.Artifact is not null && (tool.ToolId != tool.Artifact.ToolId || tool.Version != tool.Artifact.Version ||
                    !PackageReleasePolicy.IsAllowed(tool.Artifact))) ||
                    (tool.Availability == ReleaseAvailability.Available) != (tool.Artifact is not null)) return Failed();
            }
            return new ProtocolResult<ReleaseSnapshot>.Success(stored with { FromCache = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or System.Security.SecurityException)
        { return Failed(); }
    }

    private void TrySave(ReleaseSnapshot snapshot)
    {
        string? temporary = null;
        try
        {
            if (!LocalPreferenceRules.SafePath(CachePath)) return;
            Directory.CreateDirectory(_root);
            if (!LocalPreferenceRules.SafePath(CachePath)) return;
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot with { FromCache = true });
            if (bytes.Length > MaxCacheBytes) return;
            temporary = Path.Combine(_root, ".feed-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes); file.Flush(flushToDisk: true);
            }
            if (!LocalPreferenceRules.SafePath(CachePath)) return;
            File.Move(temporary, CachePath, overwrite: true);
            temporary = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or System.Security.SecurityException) { }
        finally
        {
            try { if (temporary is not null && LocalPreferenceRules.SafePath(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
    }
    private static ProtocolResult<ReleaseSnapshot> Failed() => new ProtocolResult<ReleaseSnapshot>.Failure(ProtocolFailure.ServiceUnavailable);
}
