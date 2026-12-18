using System.Buffers;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

public sealed record WebsiteTransportOptions
{
    public TimeSpan Deadline { get; init; } = TimeSpan.FromSeconds(25);
    public int MaxReadAttempts { get; init; } = 3;
    public TimeSpan BaseRetryDelay { get; init; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(2);
    public int MaxResponseBytes { get; init; } = 1024 * 1024;
}

/// <summary>Explicit opt-in network adapter, not registered by PreviewComposition.
/// A single deadline covers sends, response bodies and retries. Only known GETs may retry.
/// No automatic redirects, cookies, TLS bypass, telemetry, or credential logging.</summary>
public sealed class WebsiteTransport : IWebsiteTransport, IDisposable
{
    private readonly HttpClient _client;
    private readonly WebsiteTransportOptions _options;
    private readonly string _appVersion;
    private readonly TimeProvider _clock;
    private readonly Func<int, int> _jitter;

    // Caller must explicitly choose the live adapter. Tests should inject a mock handler instead.
    public static WebsiteTransport CreateProduction(string appVersion) => new(
        new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectTimeout = TimeSpan.FromSeconds(8),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 4,
            MaxResponseHeadersLength = 32
        }, appVersion);

    public WebsiteTransport(HttpMessageHandler handler, string appVersion,
        WebsiteTransportOptions? options = null, TimeProvider? clock = null, Func<int, int>? jitter = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _options = options ?? new();
        if (_options.Deadline <= TimeSpan.Zero || _options.Deadline > TimeSpan.FromSeconds(25) ||
            _options.MaxReadAttempts is < 1 or > 3 ||
            _options.MaxResponseBytes is < 1 or > 1024 * 1024 ||
            _options.BaseRetryDelay < TimeSpan.Zero || _options.MaxRetryDelay < _options.BaseRetryDelay ||
            _options.MaxRetryDelay > TimeSpan.FromSeconds(2))
            throw new ArgumentOutOfRangeException(nameof(options));
        // Validate version before creating a client.
        using var validated = LegacyWebsiteProtocol.CreateRequest(WebsiteOperation.Feed, appVersion);
        _appVersion = appVersion;
        _clock = clock ?? TimeProvider.System;
        _jitter = jitter ?? (max => Random.Shared.Next(max));
        _client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<WebsiteReply> SendAsync(WebsiteOperation operation, JsonElement? body = null,
        string? bearerToken = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool read = operation is WebsiteOperation.AccountMe or WebsiteOperation.ToolkitMe or WebsiteOperation.Feed or WebsiteOperation.RoadProReference;
        bool requiresAuth = operation is WebsiteOperation.AccountMe or WebsiteOperation.ToolkitMe or WebsiteOperation.Logout
            or WebsiteOperation.Handoff or WebsiteOperation.AppCode;
        // Never attach a stale session to a new login/registration/device operation.
        if ((requiresAuth && string.IsNullOrEmpty(bearerToken)) ||
            (!requiresAuth && operation != WebsiteOperation.Feed && bearerToken is not null) ||
            operation == WebsiteOperation.Event)
            return WebsiteReply.Failed(ProtocolFailure.InvalidRequest);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_options.Deadline);
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                HttpRequestMessage request;
                try { request = LegacyWebsiteProtocol.CreateRequest(operation, _appVersion, body, bearerToken); }
                catch (ArgumentException) { return WebsiteReply.Failed(ProtocolFailure.InvalidRequest); }
                catch (NotSupportedException) { return WebsiteReply.Failed(ProtocolFailure.InvalidRequest); }

                using (request)
                {
                    try
                    {
                        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                            deadline.Token).ConfigureAwait(false);
                        int status = (int)response.StatusCode;
                        if (status is >= 300 and < 400)
                            return WebsiteReply.Failed(ProtocolFailure.RedirectBlocked);

                        if (read && attempt < _options.MaxReadAttempts && IsTransientStatus(status) &&
                            RetryDelay(response, attempt) is TimeSpan retry)
                        {
                            // Dispose the current response before the next request, even if cancelled.
                            response.Dispose();
                            await Task.Delay(retry, _clock, deadline.Token).ConfigureAwait(false);
                            continue;
                        }

                        return await ReadBodyAsync(response, status, deadline.Token).ConfigureAwait(false);
                    }
                    catch (HttpRequestException ex) when (read && attempt < _options.MaxReadAttempts && IsTransientNetwork(ex))
                    {
                        await Task.Delay(Backoff(attempt), _clock, deadline.Token).ConfigureAwait(false);
                    }
                    catch (IOException) when (read && attempt < _options.MaxReadAttempts)
                    {
                        await Task.Delay(Backoff(attempt), _clock, deadline.Token).ConfigureAwait(false);
                    }
                    catch (HttpRequestException) { return WebsiteReply.Failed(ProtocolFailure.NetworkUnavailable); }
                    catch (IOException) { return WebsiteReply.Failed(ProtocolFailure.NetworkUnavailable); }
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            return WebsiteReply.Failed(ProtocolFailure.TimedOut);
        }
    }

    private async Task<WebsiteReply> ReadBodyAsync(HttpResponseMessage response, int status, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > _options.MaxResponseBytes)
            return WebsiteReply.Failed(ProtocolFailure.ResponseTooLarge);

        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var body = new MemoryStream();
        byte[] buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, 8192), token).ConfigureAwait(false)) != 0)
            {
                token.ThrowIfCancellationRequested();
                if (body.Length + read > _options.MaxResponseBytes)
                    return WebsiteReply.Failed(ProtocolFailure.ResponseTooLarge);
                body.Write(buffer, 0, read);
            }
            token.ThrowIfCancellationRequested();
            return WebsiteReply.Response(status, body.ToArray());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            if (body.TryGetBuffer(out var stored)) CryptographicOperations.ZeroMemory(stored.AsSpan());
        }
    }

    private TimeSpan? RetryDelay(HttpResponseMessage response, int attempt)
    {
        var after = response.Headers.RetryAfter;
        if (after is null) return Backoff(attempt);
        var delay = after.Delta ?? (after.Date - _clock.GetUtcNow()) ?? TimeSpan.Zero;
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        return delay <= _options.MaxRetryDelay ? delay : null;
    }

    private TimeSpan Backoff(int attempt)
    {
        var jitterMs = Math.Clamp(_jitter(101), 0, 100);
        return TimeSpan.FromMilliseconds(Math.Min(_options.MaxRetryDelay.TotalMilliseconds,
            _options.BaseRetryDelay.TotalMilliseconds * Math.Pow(2, attempt - 1) + jitterMs));
    }

    private static bool IsTransientStatus(int status) => status is 408 or 429 or 500 or 502 or 503 or 504;
    private static bool IsTransientNetwork(HttpRequestException error) => error.HttpRequestError is
        HttpRequestError.Unknown or HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError
        or HttpRequestError.ResponseEnded;

    public void Dispose() => _client.Dispose();
}
