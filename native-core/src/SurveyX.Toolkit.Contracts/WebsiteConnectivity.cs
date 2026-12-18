using System.Text.Json;

namespace SurveyX.Toolkit.Contracts;

/// <summary>HTTP response envelope. Ordinary class deliberately does not stringify body content.</summary>
public sealed class WebsiteReply
{
    private WebsiteReply(int? status, ReadOnlyMemory<byte> json, ProtocolFailure? failure)
    {
        StatusCode = status;
        Json = json;
        Failure = failure;
    }

    public int? StatusCode { get; }
    public ReadOnlyMemory<byte> Json { get; }
    public ProtocolFailure? Failure { get; }
    public static WebsiteReply Response(int status, ReadOnlyMemory<byte> json) => new(status, json, null);
    public static WebsiteReply Failed(ProtocolFailure reason) => new(null, ReadOnlyMemory<byte>.Empty, reason);
}

/// <summary>Accepts only the closed website-operation enum, not arbitrary URLs or HTTP methods.</summary>
public interface IWebsiteTransport
{
    Task<WebsiteReply> SendAsync(WebsiteOperation operation, JsonElement? body = null,
        string? bearerToken = null, CancellationToken cancellationToken = default);
}

public enum Acknowledgement { Accepted }

public abstract record AuthenticationAttempt
{
    public sealed record SignedIn(AccountSession Session) : AuthenticationAttempt;
    public sealed record NeedsVerification(VerificationChallenge Challenge) : AuthenticationAttempt;
}

public sealed class DevicePollReply(DevicePollState state, AccountSession? session = null)
{
    public DevicePollState State { get; } = state;
    public AccountSession? Session { get; } = session;
}

/// <summary>The existing SurveyX website account contract. No credential persistence here.</summary>
public interface IWebsiteAccounts
{
    Task<ProtocolResult<AuthenticationAttempt>> LoginAsync(string email, string password, CancellationToken token);
    Task<ProtocolResult<AuthenticationAttempt>> RegisterAsync(string name, string email, string password, string? organization, CancellationToken token);
    Task<ProtocolResult<AccountSession>> VerifyEmailAsync(VerificationChallenge challenge, string code, CancellationToken token);
    Task<ProtocolResult<VerificationChallenge>> ResendVerificationAsync(VerificationChallenge challenge, CancellationToken token);
    Task<ProtocolResult<Acknowledgement>> ForgotPasswordAsync(string email, CancellationToken token);
    Task<ProtocolResult<DeviceStart>> StartDeviceAsync(CancellationToken token);
    Task<ProtocolResult<DevicePollReply>> PollDeviceAsync(DeviceStart device, CancellationToken token);
    Task<ProtocolResult<AccountSession>> RestoreAsync(string bearerToken, CancellationToken token);
    Task<ProtocolResult<ToolkitPermission>> PermissionAsync(string bearerToken, CancellationToken token);
    Task<ProtocolResult<Acknowledgement>> LogoutAsync(string bearerToken, CancellationToken token);
    Task<ProtocolResult<WebHandoffLink>> HandoffAsync(string route, string bearerToken, CancellationToken token);
    Task<ProtocolResult<AppSignInCode>> AppCodeAsync(string toolId, string bearerToken, CancellationToken token);
    Task<ProtocolResult<FeedSummary>> FeedAsync(string? bearerToken, CancellationToken token);
}

/// <summary>Explicit, single-account protected token storage. Missing is success with null;
/// no identity, tester permission, verification data or password may be persisted.</summary>
public sealed class StoredSessionToken(string? value)
{
    public string? Value { get; } = value;
}

public interface IAccountTokenVault
{
    ProtocolResult<StoredSessionToken> Read();
    ProtocolResult<Acknowledgement> Save(string token);
    ProtocolResult<Acknowledgement> Clear();
}
