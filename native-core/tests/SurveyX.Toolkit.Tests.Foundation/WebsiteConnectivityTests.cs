using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class WebsiteTransportTests
{
    private static WebsiteTransportOptions FastOptions => new()
    {
        BaseRetryDelay = TimeSpan.Zero,
        MaxRetryDelay = TimeSpan.Zero
    };

    private sealed class MockHandler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> handle)
        : HttpMessageHandler
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handle(request, Interlocked.Increment(ref _calls), cancellationToken);
    }

    private static HttpResponseMessage Response(int status, string body = "{}") =>
        new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static JsonElement Json(string body) => JsonSerializer.Deserialize<JsonElement>(body);

    [Fact]
    public async Task GetRetriesTransientErrorsButKeepsOriginalDeadline()
    {
        using var handler = new MockHandler((req, n, _) =>
        {
            Assert.Equal(HttpMethod.Get, req.Method);
            Assert.Equal("https://www.surveyxdigital.com/api/toolkit/feed", req.RequestUri!.AbsoluteUri);
            return Task.FromResult(Response(n < 3 ? 503 : 200));
        });
        using var transport = new WebsiteTransport(handler, "0.5.0-preview", FastOptions, jitter: _ => 0);
        var reply = await transport.SendAsync(WebsiteOperation.Feed, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(200, reply.StatusCode);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task RetryableReadFailuresStopAtConfiguredLimit()
    {
        using var handler = new MockHandler((_, _, _) => throw new HttpRequestException("private fixture"));
        using var transport = new WebsiteTransport(handler, "1.2.0", FastOptions, jitter: _ => 0);
        var reply = await transport.SendAsync(WebsiteOperation.Feed, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ProtocolFailure.NetworkUnavailable, reply.Failure);
        Assert.Equal(3, handler.Calls);
        Assert.DoesNotContain("private fixture", reply.ToString()!);
    }

    [Theory]
    [InlineData(WebsiteOperation.Login, """{"email":"test@example.invalid","password":"fixture"}""", false)]
    [InlineData(WebsiteOperation.Register, """{"name":"Fixture","email":"test@example.invalid","password":"fixture"}""", false)]
    [InlineData(WebsiteOperation.DevicePoll, """{"poll":"fixture"}""", false)]
    [InlineData(WebsiteOperation.Logout, null, true)]
    [InlineData(WebsiteOperation.AppCode, """{"app":"excel-to-kml"}""", true)]
    public async Task UnsafeOperationsAreNeverRetriedByTransport(WebsiteOperation op, string? json, bool auth)
    {
        using var handler = new MockHandler((req, _, _) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            return Task.FromResult(Response(503));
        });
        using var transport = new WebsiteTransport(handler, "1.2.0", FastOptions);
        var reply = await transport.SendAsync(op, json is null ? null : Json(json), auth ? "fixture-token" : null,
            TestContext.Current.CancellationToken);
        Assert.Equal(503, reply.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task RetryAfterBeyondBudgetIsReturnedWithoutRetry()
    {
        using var handler = new MockHandler((_, _, _) =>
        {
            var response = Response(429);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(1));
            return Task.FromResult(response);
        });
        using var transport = new WebsiteTransport(handler, "1.2.0", FastOptions);
        var reply = await transport.SendAsync(WebsiteOperation.Feed, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(429, reply.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task RedirectIsBlockedEvenForSameOrigin()
    {
        using var handler = new MockHandler((request, _, _) =>
        {
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            var response = Response(302);
            response.Headers.Location = new Uri("https://www.surveyxdigital.com/other");
            return Task.FromResult(response);
        });
        using var transport = new WebsiteTransport(handler, "1.2.0", FastOptions);
        var reply = await transport.SendAsync(WebsiteOperation.AccountMe, bearerToken: "synthetic-token",
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ProtocolFailure.RedirectBlocked, reply.Failure);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task InvalidAuthorizationAndEventAreRejectedBeforeSending()
    {
        using var handler = new MockHandler((_, _, _) => throw new InvalidOperationException("Must not send"));
        using var transport = new WebsiteTransport(handler, "1.2.0", FastOptions);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(ProtocolFailure.InvalidRequest, (await transport.SendAsync(WebsiteOperation.AccountMe, cancellationToken: ct)).Failure);
        Assert.Equal(ProtocolFailure.InvalidRequest, (await transport.SendAsync(WebsiteOperation.Login,
            Json("""{"email":"test@example.invalid","password":"fixture"}"""), "old-token", ct)).Failure);
        Assert.Equal(ProtocolFailure.InvalidRequest, (await transport.SendAsync(WebsiteOperation.Event, cancellationToken: ct)).Failure);
        Assert.Equal(ProtocolFailure.InvalidRequest, (await transport.SendAsync(WebsiteOperation.AccountMe,
            bearerToken: "invalid\r\nvalue", cancellationToken: ct)).Failure);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task OversizedResponseBodyIsRejected()
    {
        using var handler = new MockHandler((_, _, _) => Task.FromResult(Response(200, new string('x', 65))));
        using var transport = new WebsiteTransport(handler, "1.2.0", FastOptions with { MaxResponseBytes = 64 });
        var reply = await transport.SendAsync(WebsiteOperation.Feed, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ProtocolFailure.ResponseTooLarge, reply.Failure);
    }

    private sealed class SlowStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return 0;
        }
    }

    [Fact]
    public async Task DeadlineIncludesBodyReadAfterHeaders()
    {
        using var handler = new MockHandler((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StreamContent(new SlowStream()) }));
        using var transport = new WebsiteTransport(handler, "1.2.0", FastOptions with { Deadline = TimeSpan.FromMilliseconds(100) });
        var reply = await transport.SendAsync(WebsiteOperation.Feed, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ProtocolFailure.TimedOut, reply.Failure);
    }

    [Fact]
    public async Task CallerCancellationIsNotConvertedToTimeout()
    {
        using var handler = new MockHandler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException();
        });
        using var transport = new WebsiteTransport(handler, "1.2.0", FastOptions);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            transport.SendAsync(WebsiteOperation.Feed, cancellationToken: cancel.Token));
    }
}

public sealed class WebsiteGatewayTests
{
    private sealed class FixtureTransport(Func<WebsiteOperation, JsonElement?, string?, WebsiteReply> handle) : IWebsiteTransport
    {
        public Task<WebsiteReply> SendAsync(WebsiteOperation operation, JsonElement? body = null,
            string? bearerToken = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(handle(operation, body, bearerToken));
        }
    }

    private const string Session = """{"user":{"id":"fixture-user","email":"test@example.invalid","name":"Test"},"token":"fixture-token"}""";
    private static WebsiteReply Reply(int status, string json) => WebsiteReply.Response(status, Encoding.UTF8.GetBytes(json));
    private static T Ok<T>(ProtocolResult<T> result) => Assert.IsType<ProtocolResult<T>.Success>(result).Value;

    [Fact]
    public async Task LoginNormalizesEmailButDoesNotTrimPassword()
    {
        var gateway = new WebsiteAccountGateway(new FixtureTransport((op, body, bearer) =>
        {
            Assert.Equal(WebsiteOperation.Login, op);
            Assert.Null(bearer);
            Assert.Equal("test@example.invalid", body!.Value.GetProperty("email").GetString());
            Assert.Equal(" fixture ", body.Value.GetProperty("password").GetString());
            return Reply(200, Session);
        }));
        var result = Ok(await gateway.LoginAsync(" TEST@example.invalid ", " fixture ", TestContext.Current.CancellationToken));
        var session = Assert.IsType<AuthenticationAttempt.SignedIn>(result).Session;
        Assert.Equal("fixture-token", session.Token);
        Assert.DoesNotContain("fixture-token", result.ToString());
    }

    [Fact]
    public async Task EmailChallengeAndResendPreserveExistingChallengeWhenOmitted()
    {
        var gateway = new WebsiteAccountGateway(new FixtureTransport((op, body, _) => op switch
        {
            WebsiteOperation.Login => Reply(403, """{"verifyRequired":true,"challenge":"synthetic","sentTo":"test@example.invalid"}"""),
            WebsiteOperation.ResendVerification => Reply(200, "{}"),
            WebsiteOperation.VerifyEmail => Reply(200, Session),
            _ => throw new InvalidOperationException()
        }));
        var ct = TestContext.Current.CancellationToken;
        var attempt = Ok(await gateway.LoginAsync("test@example.invalid", "fixture", ct));
        var challenge = Assert.IsType<AuthenticationAttempt.NeedsVerification>(attempt).Challenge;
        var next = Ok(await gateway.ResendVerificationAsync(challenge, ct));
        Assert.Equal(challenge.Challenge, next.Challenge);
        Assert.Equal(challenge.SentTo, next.SentTo);
        Assert.Equal("fixture-token", Ok(await gateway.VerifyEmailAsync(next, "123456", ct)).Token);
    }

    [Fact]
    public async Task DevicePollReturnsActualSessionOnlyWhenSignedIn()
    {
        int poll = 0;
        var gateway = new WebsiteAccountGateway(new FixtureTransport((op, _, bearer) => op switch
        {
            WebsiteOperation.DeviceStart => Reply(200, """{"code":"TEST123","poll":"synthetic","url":"/link"}"""),
            WebsiteOperation.DevicePoll => Reply(200, ++poll == 1 ? """{"state":"pending"}""" : Session),
            _ => throw new InvalidOperationException()
        }));
        var ct = TestContext.Current.CancellationToken;
        var device = Ok(await gateway.StartDeviceAsync(ct));
        var pending = Ok(await gateway.PollDeviceAsync(device, ct));
        Assert.Equal(DevicePollState.Pending, pending.State);
        Assert.Null(pending.Session);
        var complete = Ok(await gateway.PollDeviceAsync(device, ct));
        Assert.Equal(DevicePollState.SignedIn, complete.State);
        Assert.Equal("fixture-token", complete.Session!.Token);
    }

    [Fact]
    public async Task UnauthorizedAndTransportFailureRemainTypedWithoutServerText()
    {
        var gateway = new WebsiteAccountGateway(new FixtureTransport((op, _, _) => op switch
        {
            WebsiteOperation.AccountMe => Reply(401, """{"error":"private detail"}"""),
            WebsiteOperation.ToolkitMe => WebsiteReply.Failed(ProtocolFailure.TimedOut),
            _ => throw new InvalidOperationException()
        }));
        var ct = TestContext.Current.CancellationToken;
        var restore = Assert.IsType<ProtocolResult<AccountSession>.Failure>(await gateway.RestoreAsync("fixture", ct));
        Assert.Equal(ProtocolFailure.Unauthorized, restore.Code);
        Assert.DoesNotContain("private detail", restore.ToString());
        Assert.Equal(ProtocolFailure.TimedOut, Assert.IsType<ProtocolResult<ToolkitPermission>.Failure>(
            await gateway.PermissionAsync("fixture", ct)).Code);
    }

    [Fact]
    public async Task LogoutAcceptsEmptySuccessAndDoesNotStoreToken()
    {
        var gateway = new WebsiteAccountGateway(new FixtureTransport((op, body, bearer) =>
        {
            Assert.Equal(WebsiteOperation.Logout, op);
            Assert.Null(body);
            Assert.Equal("fixture", bearer);
            return WebsiteReply.Response(204, ReadOnlyMemory<byte>.Empty);
        }));
        Assert.Equal(Acknowledgement.Accepted, Ok(await gateway.LogoutAsync("fixture", TestContext.Current.CancellationToken)));
    }
}
