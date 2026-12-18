using System.Collections.Immutable;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Wire-format contract only. No request is sent here. No credentials are stored.
/// Phase 05 transport and account gateway consume this protocol; staging and protected storage remain separate.
/// Legacy feed metadata is for display only; it does not authorize install/update operations.</summary>
public static partial class LegacyWebsiteProtocol
{
    private const int MaxResponseBytes = 1024 * 1024;
    private static readonly Uri Origin = new("https://www.surveyxdigital.com");
    private static readonly HashSet<string> SiteHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "surveyxdigital.com", "www.surveyxdigital.com", "exceltokml.com", "www.exceltokml.com"
    };
    private static readonly HashSet<string> ToolIds = new(StringComparer.Ordinal)
    {
        "excel-to-kml", "traverse", "slope", "auto-draft", "folder-manager", "roadpro"
    };
    private static readonly HashSet<string> SignInToolIds = new(StringComparer.Ordinal)
    {
        "excel-to-kml", "traverse", "slope", "auto-draft"
    };
    private static readonly HashSet<string> WorkspacePaths = new(StringComparer.Ordinal)
    {
        "/app", "/traverse/app", "/slope-calculation/app"
    };

    private static (HttpMethod Method, string Path, string[] Required, string[] Optional) Shape(WebsiteOperation operation) =>
        operation switch
        {
            WebsiteOperation.AccountMe => (HttpMethod.Get, "/api/auth/me", [], []),
            WebsiteOperation.Login => (HttpMethod.Post, "/api/auth/login", ["email", "password"], []),
            WebsiteOperation.Register => (HttpMethod.Post, "/api/auth/register", ["name", "email", "password"], ["organization"]),
            WebsiteOperation.VerifyEmail => (HttpMethod.Post, "/api/auth/verify-email", ["challenge", "code"], []),
            WebsiteOperation.ResendVerification => (HttpMethod.Post, "/api/auth/resend-verify", ["challenge"], []),
            WebsiteOperation.ForgotPassword => (HttpMethod.Post, "/api/auth/forgot-password", ["email"], []),
            WebsiteOperation.DeviceStart => (HttpMethod.Post, "/api/auth/device/start", ["app"], []),
            WebsiteOperation.DevicePoll => (HttpMethod.Post, "/api/auth/device/poll", ["poll"], []),
            WebsiteOperation.Logout => (HttpMethod.Post, "/api/auth/logout", [], []),
            WebsiteOperation.ToolkitMe => (HttpMethod.Get, "/api/toolkit/me", [], []),
            WebsiteOperation.Feed => (HttpMethod.Get, "/api/toolkit/feed", [], []),
            WebsiteOperation.RoadProReference => (HttpMethod.Get, "/api/toolkit/roadpro", [], []),
            WebsiteOperation.Event => (HttpMethod.Post, "/api/toolkit/event", ["device", "events"], []),
            WebsiteOperation.Handoff => (HttpMethod.Post, "/api/toolkit/handoff", ["next"], []),
            WebsiteOperation.AppCode => (HttpMethod.Post, "/api/toolkit/app-code", ["app"], []),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

    public static HttpRequestMessage CreateRequest(WebsiteOperation operation, string appVersion,
        JsonElement? body = null, string? bearerToken = null)
    {
        var shape = Shape(operation);
        if (!VersionPattern().IsMatch(appVersion)) throw new ArgumentException("Invalid app version.", nameof(appVersion));
        if (bearerToken is not null && !IsBearerToken(bearerToken))
            throw new ArgumentException("Invalid bearer token.", nameof(bearerToken));
        if (shape.Required.Length == 0 && body is not null)
            throw new ArgumentException("Unexpected request body.", nameof(body));
        if (shape.Required.Length > 0)
        {
            if (body is not JsonElement j || j.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("A JSON object is required.", nameof(body));
            var names = j.EnumerateObject().Select(p => p.Name).ToArray();
            if (names.Distinct(StringComparer.Ordinal).Count() != names.Length ||
                shape.Required.Any(key => !names.Contains(key, StringComparer.Ordinal)) ||
                names.Any(key => !shape.Required.Contains(key, StringComparer.Ordinal) &&
                                 !shape.Optional.Contains(key, StringComparer.Ordinal)))
                throw new ArgumentException("Unexpected request fields.", nameof(body));
            if (operation == WebsiteOperation.Event)
            {
                // Telemetry requires separate consent and privacy review; never compose it in Phase 03.
                throw new NotSupportedException("Device event sending is disabled in the preview.");
            }
            if (j.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.String ||
                    p.Value.GetString() is not { Length: > 0 and <= 8192 }))
                throw new ArgumentException("Invalid request field.", nameof(body));
            if (operation == WebsiteOperation.Handoff && !WorkspacePaths.Contains(j.GetProperty("next").GetString()!))
                throw new ArgumentException("Unrecognized workspace.", nameof(body));
            if (operation == WebsiteOperation.AppCode && !SignInToolIds.Contains(j.GetProperty("app").GetString()!))
                throw new ArgumentException("Unrecognized sign-in application.", nameof(body));
            if (operation == WebsiteOperation.DeviceStart && j.GetProperty("app").GetString() != "Survey Toolkit")
                throw new ArgumentException("Unrecognized device app.", nameof(body));
        }
        var request = new HttpRequestMessage(shape.Method, new Uri(Origin, shape.Path));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("X-App-Name", "toolkit");
        request.Headers.Add("X-App-Platform", "windows");
        request.Headers.Add("X-App-Version", appVersion);
        if (bearerToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        if (body is JsonElement payload)
            request.Content = new StringContent(payload.GetRawText(), Encoding.UTF8, "application/json");
        return request;
    }

    public static ProtocolResult<ToolkitPermission> ReadPermission(int status, ReadOnlyMemory<byte> json) =>
        Read(status, json, root => root.TryGetProperty("tester", out var tester) &&
            tester.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? Success(new ToolkitPermission(tester.GetBoolean())) : Invalid<ToolkitPermission>());

    public static ProtocolResult<AccountSession> ReadSession(int status, ReadOnlyMemory<byte> json,
        bool requireToken = true) => Read(status, json, root =>
    {
        if (!root.TryGetProperty("user", out var user) || user.ValueKind != JsonValueKind.Object ||
            StringField(user, "id") is not { } id || StringField(user, "email") is not { } email)
            return Invalid<AccountSession>();
        var token = StringField(root, "token");
        if ((requireToken && token is null) || (token is not null && !IsBearerToken(token))) return Invalid<AccountSession>();
        return Success(new AccountSession(new AccountIdentity(id, email.ToLowerInvariant(),
            StringField(user, "name") ?? ""), token));
    });

    public static ProtocolResult<VerificationChallenge> ReadVerification(int status, ReadOnlyMemory<byte> json)
    {
        if (status < 400) return Invalid<VerificationChallenge>();
        // A legacy login/register error can request email verification; only an explicit challenge qualifies.
        return Decode(json, root => root.TryGetProperty("verifyRequired", out var flag) &&
            flag.ValueKind == JsonValueKind.True && StringField(root, "challenge") is { } challenge
                ? Success(new VerificationChallenge(challenge, StringField(root, "sentTo") ?? "your email"))
                : Fail<VerificationChallenge>(StatusFailure(status)));
    }

    public static ProtocolResult<VerificationChallenge> ReadResentVerification(int status, ReadOnlyMemory<byte> json,
        VerificationChallenge previous) =>
        Read(status, json, root => Success(new VerificationChallenge(
            StringField(root, "challenge") ?? previous.Challenge, StringField(root, "sentTo") ?? previous.SentTo)));

    public static ProtocolResult<Acknowledgement> ReadAcknowledgement(int status, ReadOnlyMemory<byte> json) =>
        status is >= 200 and < 300
            ? (json.IsEmpty ? Success(Acknowledgement.Accepted) : Decode(json, _ => Success(Acknowledgement.Accepted)))
            : Fail<Acknowledgement>(StatusFailure(status));

    public static ProtocolResult<DeviceStart> ReadDeviceStart(int status, ReadOnlyMemory<byte> json) =>
        Read(status, json, root =>
        {
            if (StringField(root, "code") is not { } code || StringField(root, "poll") is not { } poll)
                return Invalid<DeviceStart>();
            var raw = StringField(root, "url") ?? "/link";
            Uri? url;
            if (raw == "/link")
                url = new Uri(Origin, "/link?code=" + Uri.EscapeDataString(code));
            else if (!Uri.TryCreate(raw, UriKind.Absolute, out url))
                return Invalid<DeviceStart>();
            if (!IsSecureWebsite(url, allowAuth: true)) return Invalid<DeviceStart>();
            return Success(new DeviceStart(code, poll, url));
        });

    public static ProtocolResult<DevicePollState> ReadDevicePoll(int status, ReadOnlyMemory<byte> json) =>
        Read(status, json, root =>
        {
            if (root.TryGetProperty("user", out var user) && user.ValueKind != JsonValueKind.Null)
            {
                if (user.ValueKind == JsonValueKind.Object && StringField(user, "id") is not null &&
                    StringField(user, "email") is not null && StringField(root, "token") is not null)
                    return Success(DevicePollState.SignedIn);
                return Invalid<DevicePollState>();
            }
            return Success(StringField(root, "state") is "expired" or "denied"
                ? DevicePollState.ExpiredOrDenied : DevicePollState.Pending);
        });

    public static ProtocolResult<WebHandoffLink> ReadHandoff(int status, ReadOnlyMemory<byte> json) =>
        Read(status, json, root =>
        {
            if (StringField(root, "url") is not { } raw ||
                !Uri.TryCreate(raw, UriKind.Absolute, out var url) ||
                !IsSecureWebsite(url) || url.Host != Origin.Host ||
                url.AbsolutePath != "/api/toolkit/handoff" || url.Fragment.Length != 0)
                return Invalid<WebHandoffLink>();
            return Success(new WebHandoffLink(url));
        });

    public static ProtocolResult<AppSignInCode> ReadAppCode(int status, ReadOnlyMemory<byte> json) =>
        Read(status, json, root => StringField(root, "code") is { } code && CodePattern().IsMatch(code)
            ? Success(new AppSignInCode(code)) : Invalid<AppSignInCode>());

    public static ProtocolResult<FeedSummary> ReadFeed(int status, ReadOnlyMemory<byte> json) =>
        Read(status, json, root =>
        {
            if (!root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Number ||
                !schema.TryGetInt32(out int value) || value != 1)
                return Fail<FeedSummary>(ProtocolFailure.UnsupportedSchema);
            if (!root.TryGetProperty("tools", out var tools) || tools.ValueKind != JsonValueKind.Array ||
                tools.GetArrayLength() > 100)
                return Invalid<FeedSummary>();
            var builder = ImmutableArray.CreateBuilder<FeedToolSummary>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tool in tools.EnumerateArray())
            {
                if (tool.ValueKind != JsonValueKind.Object || StringField(tool, "id") is not { } id ||
                    !ToolIds.Contains(id)) continue;
                if (!seen.Add(id)) return Invalid<FeedSummary>();
                if (StringField(tool, "name") is not { } name || StringField(tool, "platform") is null ||
                    StringField(tool, "page") is not { } raw ||
                    !Uri.TryCreate(raw, UriKind.Absolute, out var page) || !IsSecureWebsite(page) ||
                    !tool.TryGetProperty("install", out var install) ||
                    install.ValueKind != JsonValueKind.Object ||
                    StringField(install, "kind") is not ("installer" or "zip" or "autocad-bundle")) continue;
                var version = StringField(tool, "version");
                builder.Add(new(id, name, version is not null && VersionPattern().IsMatch(version) ? version : null, page));
            }
            return builder.Count == 0 ? Invalid<FeedSummary>() : Success(new FeedSummary(1, builder.ToImmutable()));
        });

    internal static bool IsBearerToken(string token) =>
        token.Length is > 0 and <= 8192 && token.All(c => !char.IsWhiteSpace(c) && !char.IsControl(c));

    private static bool IsSecureWebsite(Uri url, bool allowAuth = false) =>
        url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0 &&
        (SiteHosts.Contains(url.Host) || (allowAuth && url.Host is "auth.surveyxdigital.com" or "auth.exceltokml.com"));

    private static string? StringField(JsonElement root, string name) =>
        root.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String &&
        field.GetString() is { Length: > 0 and <= 8192 } value && !string.IsNullOrWhiteSpace(value)
            ? value : null;

    private static ProtocolFailure StatusFailure(int status) => status switch
    {
        401 => ProtocolFailure.Unauthorized,
        403 => ProtocolFailure.Forbidden,
        429 or >= 500 => ProtocolFailure.ServiceUnavailable,
        _ => ProtocolFailure.ServerRejected
    };

    private static ProtocolResult<T> Read<T>(int status, ReadOnlyMemory<byte> json,
        Func<JsonElement, ProtocolResult<T>> parse) =>
        status is >= 200 and < 300 ? Decode(json, parse) : Fail<T>(StatusFailure(status));

    private static ProtocolResult<T> Decode<T>(ReadOnlyMemory<byte> json,
        Func<JsonElement, ProtocolResult<T>> parse)
    {
        if (json.Length is 0 or > MaxResponseBytes) return Invalid<T>();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 24 });
            return doc.RootElement.ValueKind == JsonValueKind.Object && !HasDuplicateKeys(doc.RootElement)
                ? parse(doc.RootElement) : Invalid<T>();
        }
        catch (JsonException) { return Invalid<T>(); }
    }

    private static bool HasDuplicateKeys(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return node.EnumerateObject().Any(p => !seen.Add(p.Name) || HasDuplicateKeys(p.Value));
        }
        return node.ValueKind == JsonValueKind.Array && node.EnumerateArray().Any(HasDuplicateKeys);
    }

    private static ProtocolResult<T> Success<T>(T value) => new ProtocolResult<T>.Success(value);
    private static ProtocolResult<T> Fail<T>(ProtocolFailure code) => new ProtocolResult<T>.Failure(code);
    private static ProtocolResult<T> Invalid<T>() => Fail<T>(ProtocolFailure.InvalidResponse);

    [GeneratedRegex(@"^[0-9]+(?:\.[0-9]+){1,3}(?:[-+][A-Za-z0-9.\-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
