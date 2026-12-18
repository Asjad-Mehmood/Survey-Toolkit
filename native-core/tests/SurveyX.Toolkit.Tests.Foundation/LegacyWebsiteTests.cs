using System.Net;
using System.Text;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class LegacyWebsiteTests
{
    private static byte[] Json(string value) => Encoding.UTF8.GetBytes(value);
    private static JsonElement Payload(string value) => JsonSerializer.Deserialize<JsonElement>(value);
    private static byte[] Fixture(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "fixtures", "legacy-website.json")));
        return Json(doc.RootElement.GetProperty(name).GetRawText());
    }
    private static T Success<T>(ProtocolResult<T> value) => Assert.IsType<ProtocolResult<T>.Success>(value).Value;
    private static void Failure<T>(ProtocolResult<T> value, ProtocolFailure reason) =>
        Assert.Equal(reason, Assert.IsType<ProtocolResult<T>.Failure>(value).Code);

    [Fact]
    public async Task LoginWireContractThroughMockHandler()
    {
        using var client = new HttpClient(new MockHandler());
        using var request = LegacyWebsiteProtocol.CreateRequest(WebsiteOperation.Login, "0.3.0-preview",
            Payload("""{"email":"test@example.invalid","password":"not-a-real-password"}"""));
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var session = Success(LegacyWebsiteProtocol.ReadSession((int)response.StatusCode,
            await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)));
        Assert.Equal("test@example.invalid", session.User.Email);
        Assert.Equal("synthetic-token-not-real", session.Token);
        Assert.DoesNotContain("synthetic-token-not-real", session.ToString()!);
    }

    private sealed class MockHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://www.surveyxdigital.com/api/auth/login", request.RequestUri!.AbsoluteUri);
            Assert.Equal("toolkit", Assert.Single(request.Headers.GetValues("X-App-Name")));
            Assert.Equal("windows", Assert.Single(request.Headers.GetValues("X-App-Platform")));
            Assert.Equal("0.3.0-preview", Assert.Single(request.Headers.GetValues("X-App-Version")));
            Assert.Equal("application/json", Assert.Single(request.Headers.Accept).MediaType);
            Assert.Null(request.Headers.Authorization);
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync(token));
            Assert.Equal("test@example.invalid", body.RootElement.GetProperty("email").GetString());
            Assert.Equal("not-a-real-password", body.RootElement.GetProperty("password").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Fixture("login")) };
        }
    }

    [Theory]
    [InlineData(WebsiteOperation.AccountMe, "/api/auth/me")]
    [InlineData(WebsiteOperation.ToolkitMe, "/api/toolkit/me")]
    [InlineData(WebsiteOperation.Feed, "/api/toolkit/feed")]
    public void ReadMethodsHaveExpectedRoutes(WebsiteOperation op, string path)
    {
        using var request = LegacyWebsiteProtocol.CreateRequest(op, "1.2.0", bearerToken: "synthetic");
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Null(request.Content);
        Assert.Equal(path, request.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal("synthetic", request.Headers.Authorization.Parameter);
    }

    [Theory]
    [InlineData(WebsiteOperation.Register, "/api/auth/register", """{"name":"Test","email":"t@example.invalid","password":"placeholder","organization":"Test"}""")]
    [InlineData(WebsiteOperation.VerifyEmail, "/api/auth/verify-email", """{"challenge":"fixture","code":"123456"}""")]
    [InlineData(WebsiteOperation.ResendVerification, "/api/auth/resend-verify", """{"challenge":"fixture"}""")]
    [InlineData(WebsiteOperation.ForgotPassword, "/api/auth/forgot-password", """{"email":"t@example.invalid"}""")]
    [InlineData(WebsiteOperation.DeviceStart, "/api/auth/device/start", """{"app":"Survey Toolkit"}""")]
    [InlineData(WebsiteOperation.DevicePoll, "/api/auth/device/poll", """{"poll":"fixture"}""")]
    [InlineData(WebsiteOperation.Handoff, "/api/toolkit/handoff", """{"next":"/traverse/app"}""")]
    [InlineData(WebsiteOperation.AppCode, "/api/toolkit/app-code", """{"app":"excel-to-kml"}""")]
    public void WriteMethodsHaveExpectedRoutes(WebsiteOperation op, string path, string payload)
    {
        using var request = LegacyWebsiteProtocol.CreateRequest(op, "1.2.0", Payload(payload));
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(path, request.RequestUri!.AbsolutePath);
        Assert.NotNull(request.Content);
    }

    [Fact]
    public void LogoutIsBodylessPostAndTelemetryIsDisabled()
    {
        using var request = LegacyWebsiteProtocol.CreateRequest(WebsiteOperation.Logout, "1.2.0");
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/api/auth/logout", request.RequestUri!.AbsolutePath);
        Assert.Null(request.Content);
        Assert.Throws<NotSupportedException>(() => LegacyWebsiteProtocol.CreateRequest(WebsiteOperation.Event,
            "1.2.0", Payload("""{"device":{},"events":[]}""")));
    }

    [Theory]
    [InlineData(WebsiteOperation.Login, """{"email":"test"}""")]
    [InlineData(WebsiteOperation.Login, """{"email":"test","password":"x","token":"extra"}""")]
    [InlineData(WebsiteOperation.Login, """{"email":"test","email":"other","password":"x"}""")]
    [InlineData(WebsiteOperation.Handoff, """{"next":"//evil.example"}""")]
    [InlineData(WebsiteOperation.AppCode, """{"app":"roadpro"}""")]
    public void WrongRequestFieldsAreRejected(WebsiteOperation op, string body) =>
        Assert.Throws<ArgumentException>(() => LegacyWebsiteProtocol.CreateRequest(op, "1.2.0", Payload(body)));

    [Fact]
    public void VerificationChallengeRequiresExplicitFlag()
    {
        var challenge = Success(LegacyWebsiteProtocol.ReadVerification(403, Fixture("verify")));
        Assert.Equal("synthetic-challenge", challenge.Challenge);
        Assert.DoesNotContain("synthetic-challenge", challenge.ToString()!);
        Failure(LegacyWebsiteProtocol.ReadVerification(403, Json("""{"error":"private detail"}""")), ProtocolFailure.Forbidden);
    }

    [Fact]
    public void RestoreCanUseExistingTokenButLoginCannotOmitIt()
    {
        byte[] user = Json("""{"user":{"id":"fixture","email":"t@example.invalid"}}""");
        Failure(LegacyWebsiteProtocol.ReadSession(200, user), ProtocolFailure.InvalidResponse);
        Assert.Null(Success(LegacyWebsiteProtocol.ReadSession(200, user, requireToken: false)).Token);
        Failure(LegacyWebsiteProtocol.ReadSession(401, user), ProtocolFailure.Unauthorized);
    }

    [Fact]
    public void DevicePollingAndPermissionStatesAreTyped()
    {
        var device = Success(LegacyWebsiteProtocol.ReadDeviceStart(200, Fixture("deviceStart")));
        Assert.Equal("https://www.surveyxdigital.com/link?code=TEST123", device.Url.AbsoluteUri);
        Assert.Equal(DevicePollState.Pending, Success(LegacyWebsiteProtocol.ReadDevicePoll(200, Fixture("pending"))));
        Assert.Equal(DevicePollState.ExpiredOrDenied, Success(LegacyWebsiteProtocol.ReadDevicePoll(200, Fixture("expired"))));
        Assert.Equal(DevicePollState.SignedIn, Success(LegacyWebsiteProtocol.ReadDevicePoll(200, Fixture("login"))));
        Assert.True(Success(LegacyWebsiteProtocol.ReadPermission(200, Fixture("beta"))).IsTester);
        Assert.False(Success(LegacyWebsiteProtocol.ReadPermission(200, Json("""{"tester":false}"""))).IsTester);
        Failure(LegacyWebsiteProtocol.ReadPermission(200, Json("""{"tester":"true"}""")), ProtocolFailure.InvalidResponse);
    }

    [Theory]
    [InlineData("https://evil.example/api/toolkit/handoff")]
    [InlineData("http://www.surveyxdigital.com/api/toolkit/handoff")]
    [InlineData("https://www.surveyxdigital.com:8443/api/toolkit/handoff")]
    [InlineData("https://www.surveyxdigital.com@evil.example/api/toolkit/handoff")]
    [InlineData("https://www.surveyxdigital.com/other")]
    public void HandoffRejectsUntrustedUrl(string url) =>
        Failure(LegacyWebsiteProtocol.ReadHandoff(200, Json(JsonSerializer.Serialize(new { url }))), ProtocolFailure.InvalidResponse);

    [Fact]
    public void HandoffAndCodeAreValidatedAndNotPrinted()
    {
        var link = Success(LegacyWebsiteProtocol.ReadHandoff(200,
            Json("""{"url":"https://www.surveyxdigital.com/api/toolkit/handoff?token=synthetic"}""")));
        Assert.Equal("/api/toolkit/handoff", link.Url.AbsolutePath);
        Assert.DoesNotContain("synthetic", link.ToString()!);
        string code = new('a', 64);
        var secret = Success(LegacyWebsiteProtocol.ReadAppCode(200, Json(JsonSerializer.Serialize(new { code }))));
        Assert.Equal(code, secret.Code);
        Assert.DoesNotContain(code, secret.ToString()!);
        Failure(LegacyWebsiteProtocol.ReadAppCode(200, Json("""{"code":"bad"}""")), ProtocolFailure.InvalidResponse);
    }

    [Fact]
    public void FeedFiltersOnlyDisplayMetadataAndChecksSchema()
    {
        var feed = Success(LegacyWebsiteProtocol.ReadFeed(200, Fixture("feed")));
        Assert.Equal(1, feed.Schema);
        Assert.Equal(3, feed.Tools.Length);
        Assert.Equal("4.4.3", feed.Tools[0].Version);
        Assert.Null(feed.Tools[2].Version);
        Failure(LegacyWebsiteProtocol.ReadFeed(200, Json("""{"schema":2,"tools":[]}""")), ProtocolFailure.UnsupportedSchema);
        Failure(LegacyWebsiteProtocol.ReadFeed(200, Json("""{"schema":1,"schema":1,"tools":[]}""")), ProtocolFailure.InvalidResponse);
    }

    [Fact]
    public void FeedRejectsDuplicateIdsAndSkipsUntrustedPages()
    {
        const string tool = """{"id":"slope","name":"Slope Calculator","platform":"Windows","page":"https://www.surveyxdigital.com/slope-calculation","install":{"kind":"installer"}}""";
        Failure(LegacyWebsiteProtocol.ReadFeed(200, Json("""{"schema":1,"tools":[""" + tool + "," + tool + "]}")), ProtocolFailure.InvalidResponse);
        Failure(LegacyWebsiteProtocol.ReadFeed(200, Json("""{"schema":1,"tools":[""" + tool.Replace("www.surveyxdigital.com", "evil.example", StringComparison.Ordinal) + "]}")), ProtocolFailure.InvalidResponse);
    }

    [Theory]
    [InlineData(401, ProtocolFailure.Unauthorized)]
    [InlineData(403, ProtocolFailure.Forbidden)]
    [InlineData(429, ProtocolFailure.ServiceUnavailable)]
    [InlineData(503, ProtocolFailure.ServiceUnavailable)]
    public void ServerErrorsUseTypedReasons(int status, ProtocolFailure expected) =>
        Failure(LegacyWebsiteProtocol.ReadPermission(status, Json("""{"error":{"message":"private server detail"}}""")), expected);

    [Fact]
    public void MalformedDuplicateAndOversizedJsonAreRejected()
    {
        Failure(LegacyWebsiteProtocol.ReadPermission(200, Json("<html>")), ProtocolFailure.InvalidResponse);
        Failure(LegacyWebsiteProtocol.ReadPermission(200, Json("""{"tester":true,"tester":false}""")), ProtocolFailure.InvalidResponse);
        Failure(LegacyWebsiteProtocol.ReadPermission(200, new byte[1024 * 1024 + 1]), ProtocolFailure.InvalidResponse);
    }
}
