using System.Collections.Immutable;

namespace SurveyX.Toolkit.Contracts;

// Closed vocabulary based on pinned legacy client. No arbitrary URL endpoint.
public enum WebsiteOperation
{
    AccountMe, Login, Register, VerifyEmail, ResendVerification, ForgotPassword,
    DeviceStart, DevicePoll, Logout, ToolkitMe, Feed, Event, Handoff, AppCode, RoadProReference
}

public enum ProtocolFailure
{
    InvalidResponse, UnsupportedSchema, Unauthorized, Forbidden, VerificationRequired,
    ExpiredOrDenied, ServiceUnavailable, ServerRejected,
    InvalidRequest, NetworkUnavailable, TimedOut, RedirectBlocked, ResponseTooLarge, SessionStorageUnavailable
}

public abstract record ProtocolResult<T>
{
    public sealed record Success(T Value) : ProtocolResult<T>;
    public sealed record Failure(ProtocolFailure Code) : ProtocolResult<T>;
}

// Public display metadata only. Download/install data is deliberately not a capability here.
public sealed record FeedSummary(int Schema, ImmutableArray<FeedToolSummary> Tools);
public sealed record FeedToolSummary(string Id, string Name, string? Version, Uri ProductPage);
public sealed record ToolkitPermission(bool IsTester);
public enum DevicePollState { Pending, SignedIn, ExpiredOrDenied }

// Sensitive response models use ordinary classes to avoid record-generated ToString() of secrets.
public sealed class VerificationChallenge(string challenge, string sentTo)
{
    public string Challenge { get; } = challenge;
    public string SentTo { get; } = sentTo;
}
public sealed class AccountIdentity(string id, string email, string name)
{
    public string Id { get; } = id;
    public string Email { get; } = email;
    public string Name { get; } = name;
}
public sealed class AccountSession(AccountIdentity user, string? token)
{
    public AccountIdentity User { get; } = user;
    public string? Token { get; } = token;
}
public sealed class DeviceStart(string code, string poll, Uri url)
{
    public string Code { get; } = code;
    public string Poll { get; } = poll;
    public Uri Url { get; } = url;
}
public sealed class AppSignInCode(string code)
{
    public string Code { get; } = code;
}
public sealed class WebHandoffLink(Uri url)
{
    public Uri Url { get; } = url;
}
