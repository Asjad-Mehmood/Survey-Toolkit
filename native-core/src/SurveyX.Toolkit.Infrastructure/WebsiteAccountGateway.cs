using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Typed integration with legacy request/response contracts. This service does not
/// persist passwords, poll automatically, launch a browser, or register itself in PreviewComposition.</summary>
public sealed class WebsiteAccountGateway(IWebsiteTransport transport) : IWebsiteAccounts
{
    public Task<ProtocolResult<AuthenticationAttempt>> LoginAsync(string email, string password, CancellationToken token) =>
        AuthenticateAsync(WebsiteOperation.Login, new { email = NormalizeEmail(email), password }, token);

    public Task<ProtocolResult<AuthenticationAttempt>> RegisterAsync(string name, string email, string password,
        string? organization, CancellationToken token)
    {
        var fields = new Dictionary<string, string>
        {
            ["name"] = name.Trim(), ["email"] = NormalizeEmail(email), ["password"] = password
        };
        if (!string.IsNullOrWhiteSpace(organization)) fields["organization"] = organization.Trim();
        return AuthenticateAsync(WebsiteOperation.Register, fields, token);
    }

    private async Task<ProtocolResult<AuthenticationAttempt>> AuthenticateAsync<T>(WebsiteOperation op, T body, CancellationToken token)
    {
        var reply = await transport.SendAsync(op, JsonSerializer.SerializeToElement(body), cancellationToken: token)
            .ConfigureAwait(false);
        if (reply.Failure is ProtocolFailure failure) return Fail<AuthenticationAttempt>(failure);
        int status = reply.StatusCode!.Value;
        if (status is >= 200 and < 300)
        {
            var session = LegacyWebsiteProtocol.ReadSession(status, reply.Json);
            return session switch
            {
                ProtocolResult<AccountSession>.Success ok => Ok<AuthenticationAttempt>(new AuthenticationAttempt.SignedIn(ok.Value)),
                ProtocolResult<AccountSession>.Failure bad => Fail<AuthenticationAttempt>(bad.Code),
                _ => Fail<AuthenticationAttempt>(ProtocolFailure.InvalidResponse)
            };
        }
        var verify = LegacyWebsiteProtocol.ReadVerification(status, reply.Json);
        if (verify is ProtocolResult<VerificationChallenge>.Success challenge)
            return Ok<AuthenticationAttempt>(new AuthenticationAttempt.NeedsVerification(challenge.Value));
        return MapFailure<AuthenticationAttempt>(LegacyWebsiteProtocol.ReadSession(status, reply.Json));
    }

    public Task<ProtocolResult<AccountSession>> VerifyEmailAsync(VerificationChallenge challenge, string code, CancellationToken token) =>
        Send(WebsiteOperation.VerifyEmail, new { challenge = challenge.Challenge, code = code.Trim() }, null,
            (status, json) => LegacyWebsiteProtocol.ReadSession(status, json), token);

    public Task<ProtocolResult<VerificationChallenge>> ResendVerificationAsync(VerificationChallenge challenge, CancellationToken token) =>
        Send(WebsiteOperation.ResendVerification, new { challenge = challenge.Challenge }, null,
            (status, json) => LegacyWebsiteProtocol.ReadResentVerification(status, json, challenge), token);

    public Task<ProtocolResult<Acknowledgement>> ForgotPasswordAsync(string email, CancellationToken token) =>
        Send(WebsiteOperation.ForgotPassword, new { email = NormalizeEmail(email) }, null,
            LegacyWebsiteProtocol.ReadAcknowledgement, token);

    public Task<ProtocolResult<DeviceStart>> StartDeviceAsync(CancellationToken token) =>
        Send(WebsiteOperation.DeviceStart, new { app = "Survey Toolkit" }, null, LegacyWebsiteProtocol.ReadDeviceStart, token);

    public Task<ProtocolResult<DevicePollReply>> PollDeviceAsync(DeviceStart device, CancellationToken token) =>
        Send(WebsiteOperation.DevicePoll, new { poll = device.Poll }, null, (status, json) =>
        {
            var state = LegacyWebsiteProtocol.ReadDevicePoll(status, json);
            if (state is ProtocolResult<DevicePollState>.Failure failed) return Fail<DevicePollReply>(failed.Code);
            if (state is not ProtocolResult<DevicePollState>.Success ok) return Fail<DevicePollReply>(ProtocolFailure.InvalidResponse);
            if (ok.Value != DevicePollState.SignedIn) return Ok(new DevicePollReply(ok.Value));
            var session = LegacyWebsiteProtocol.ReadSession(status, json);
            return session is ProtocolResult<AccountSession>.Success signedIn
                ? Ok(new DevicePollReply(ok.Value, signedIn.Value)) : Fail<DevicePollReply>(ProtocolFailure.InvalidResponse);
        }, token);

    public Task<ProtocolResult<AccountSession>> RestoreAsync(string bearerToken, CancellationToken token) =>
        Send(WebsiteOperation.AccountMe, (object?)null, bearerToken,
            (status, json) => LegacyWebsiteProtocol.ReadSession(status, json, requireToken: false), token);

    public Task<ProtocolResult<ToolkitPermission>> PermissionAsync(string bearerToken, CancellationToken token) =>
        Send(WebsiteOperation.ToolkitMe, (object?)null, bearerToken, LegacyWebsiteProtocol.ReadPermission, token);

    public Task<ProtocolResult<Acknowledgement>> LogoutAsync(string bearerToken, CancellationToken token) =>
        Send(WebsiteOperation.Logout, (object?)null, bearerToken, LegacyWebsiteProtocol.ReadAcknowledgement, token);

    public Task<ProtocolResult<WebHandoffLink>> HandoffAsync(string route, string bearerToken, CancellationToken token) =>
        Send(WebsiteOperation.Handoff, new { next = route }, bearerToken, LegacyWebsiteProtocol.ReadHandoff, token);

    public Task<ProtocolResult<AppSignInCode>> AppCodeAsync(string toolId, string bearerToken, CancellationToken token) =>
        Send(WebsiteOperation.AppCode, new { app = toolId }, bearerToken, LegacyWebsiteProtocol.ReadAppCode, token);

    public Task<ProtocolResult<FeedSummary>> FeedAsync(string? bearerToken, CancellationToken token) =>
        Send(WebsiteOperation.Feed, (object?)null, bearerToken, LegacyWebsiteProtocol.ReadFeed, token);

    private async Task<ProtocolResult<T>> Send<T, TBody>(WebsiteOperation op, TBody body, string? bearer,
        Func<int, ReadOnlyMemory<byte>, ProtocolResult<T>> parse, CancellationToken token)
    {
        var reply = await transport.SendAsync(op, body is null ? null : JsonSerializer.SerializeToElement(body),
            bearer, token).ConfigureAwait(false);
        return reply.Failure is ProtocolFailure failure
            ? Fail<T>(failure)
            : parse(reply.StatusCode!.Value, reply.Json);
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
    private static ProtocolResult<T> Ok<T>(T value) => new ProtocolResult<T>.Success(value);
    private static ProtocolResult<T> Fail<T>(ProtocolFailure reason) => new ProtocolResult<T>.Failure(reason);
    private static ProtocolResult<T> MapFailure<T>(ProtocolResult<AccountSession> result) =>
        result is ProtocolResult<AccountSession>.Failure fail ? Fail<T>(fail.Code) : Fail<T>(ProtocolFailure.InvalidResponse);
}
