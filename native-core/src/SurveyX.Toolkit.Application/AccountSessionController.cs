using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Application;

public enum SessionState { SignedOut, VerificationRequired, SignedIn, Offline, Unverified, DevicePending }
public enum SavedSessionState { NotChecked, NotSaved, Saved, Unavailable }
public enum SessionAction { Completed, Busy, Superseded, VerificationRequired, Failed, Cancelled, DevicePending, PollTooSoon }

/// <summary>Only the user-facing browser challenge, never the polling secret.</summary>
public sealed class DeviceSignInPrompt(string code, Uri url)
{
    public string Code { get; } = code;
    public Uri Url { get; } = url;
}

/// <summary>Token-free UI state. Identity is not proof of tester authorization.</summary>
public sealed record SessionView(SessionState State, bool TesterAuthorized, AccountIdentity? Identity,
    string? VerificationDestination, ProtocolFailure? Failure, DeviceSignInPrompt? Device = null, SavedSessionState SavedSession = SavedSessionState.NotChecked, bool PermissionFresh = false);
public sealed record SessionOutcome(SessionAction Action, ProtocolFailure? Failure = null);

/// <summary>Session state machine with optional explicit protected-token storage. Never launches a browser or
/// transfers credentials to the UI. Only a recent positive server permission check grants tester access.
/// No concurrent sign-in or refresh; sign-out immediately invalidates late results.</summary>
public sealed class AccountSessionController(IWebsiteAccounts accounts, TimeProvider clock, IAccountTokenVault? vault = null) : IAccountStatus
{
    private static readonly TimeSpan PermissionLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DeviceLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DevicePollInterval = TimeSpan.FromSeconds(3);
    private readonly object _gate = new();
    private long _epoch;
    private bool _busy, _signingOut;
    private string? _token;
    private AccountIdentity? _identity;
    private VerificationChallenge? _challenge;
    private DeviceStart? _device;
    private long _deviceAt, _lastDevicePoll;
    private SessionState _state;
    private ProtocolFailure? _failure;
    private long? _permissionAt;
    private bool _tester;
    private SavedSessionState _savedState = SavedSessionState.NotChecked;
    private bool _storageBlocked;

    public SessionView View
    {
        get
        {
            lock (_gate)
            {
                bool expired = _device is not null && DeviceExpired();
                return new(expired ? SessionState.SignedOut : _state, HasFreshPermission(), _identity,
                    _challenge?.SentTo, expired ? ProtocolFailure.ExpiredOrDenied : _failure,
                    _device is not null && !expired ? new DeviceSignInPrompt(_device.Code, _device.Url) : null, _savedState, _state == SessionState.SignedIn && PermissionIsFresh());
            }
        }
    }

    public ValueTask<AccountSnapshot> GetStatusAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (_gate)
            return ValueTask.FromResult(new AccountSnapshot(_state switch
            {
                SessionState.SignedOut or SessionState.VerificationRequired or SessionState.DevicePending => AccountAccess.Anonymous,
                SessionState.Offline => AccountAccess.Offline,
                SessionState.SignedIn when HasFreshPermission() => AccountAccess.Authorized,
                SessionState.SignedIn when PermissionIsFresh() => AccountAccess.Denied,
                _ => AccountAccess.Unknown
            }));
    }

    public Task<SessionOutcome> LoginAsync(string email, string password, CancellationToken token = default) =>
        AuthenticateAsync(ct => accounts.LoginAsync(email, password, ct), token);

    public Task<SessionOutcome> RegisterAsync(string name, string email, string password, string? organization,
        CancellationToken token = default) =>
        AuthenticateAsync(ct => accounts.RegisterAsync(name, email, password, organization, ct), token);

    private Task<SessionOutcome> AuthenticateAsync(Func<CancellationToken, Task<ProtocolResult<AuthenticationAttempt>>> work,
        CancellationToken token) => RunAsync(async (epoch, ct) =>
    {
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            if (_token is not null) return new(SessionAction.Failed, ProtocolFailure.InvalidRequest);
            if (!ClearSavedLocked()) return StorageFailure();
            Clear(SessionState.SignedOut);
        }
        var result = await work(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (result is ProtocolResult<AuthenticationAttempt>.Success success)
        {
            if (success.Value is AuthenticationAttempt.NeedsVerification verify)
            {
                lock (_gate)
                {
                    if (_epoch != epoch) return new(SessionAction.Superseded);
                    _challenge = verify.Challenge;
                    _state = SessionState.VerificationRequired;
                    return new(SessionAction.VerificationRequired);
                }
            }
            if (success.Value is AuthenticationAttempt.SignedIn signedIn)
                return await EstablishAsync(epoch, signedIn.Session, null, ct).ConfigureAwait(false);
        }
        return SetFailure(epoch, FailureOf(result), preserveSession: false);
    }, token);

    public Task<SessionOutcome> VerifyAsync(string code, CancellationToken token = default) =>
        RunAsync(async (epoch, ct) =>
        {
            VerificationChallenge? challenge;
            lock (_gate)
            {
                if (_epoch != epoch) return new(SessionAction.Superseded);
                challenge = _challenge;
            }
            if (challenge is null) return new(SessionAction.Failed, ProtocolFailure.InvalidRequest);
            var result = await accounts.VerifyEmailAsync(challenge, code, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (result is ProtocolResult<AccountSession>.Success success)
                return await EstablishAsync(epoch, success.Value, null, ct).ConfigureAwait(false);
            return SetFailure(epoch, FailureOf(result), preserveSession: true);
        }, token);

    public Task<SessionOutcome> ResendAsync(CancellationToken token = default) => RunAsync(async (epoch, ct) =>
    {
        VerificationChallenge? challenge;
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            challenge = _challenge;
        }
        if (challenge is null) return new(SessionAction.Failed, ProtocolFailure.InvalidRequest);
        var result = await accounts.ResendVerificationAsync(challenge, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            if (result is ProtocolResult<VerificationChallenge>.Success success)
            {
                _challenge = success.Value;
                _failure = null;
                return new(SessionAction.VerificationRequired);
            }
            _failure = FailureOf(result);
            return new(SessionAction.Failed, _failure);
        }
    }, token);

    /// <summary>Starts a browser device challenge on explicit user action. The UI chooses
    /// whether to open the validated browser URL; this controller never launches it.</summary>
    public Task<SessionOutcome> StartDeviceAsync(CancellationToken token = default) => RunAsync(async (epoch, ct) =>
    {
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            if (_token is not null) return new(SessionAction.Failed, ProtocolFailure.InvalidRequest);
            if (!ClearSavedLocked()) return StorageFailure();
            Clear(SessionState.SignedOut);
        }
        var result = await accounts.StartDeviceAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (result is not ProtocolResult<DeviceStart>.Success success)
            return SetFailure(epoch, FailureOf(result), preserveSession: false);
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            _device = success.Value;
            _deviceAt = _lastDevicePoll = clock.GetTimestamp();
            _state = SessionState.DevicePending;
            return new(SessionAction.DevicePending);
        }
    }, token);

    /// <summary>One explicit poll. The UI may repeat after three seconds; no hidden
    /// scheduler, duplicate request, or unlimited polling. Server expiry takes priority;
    /// local expiry is a conservative five-minute upper bound from challenge receipt.</summary>
    public Task<SessionOutcome> PollDeviceAsync(CancellationToken token = default) => RunAsync(async (epoch, ct) =>
    {
        DeviceStart? device;
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            device = _device;
            if (device is null) return new(SessionAction.Failed, ProtocolFailure.InvalidRequest);
            if (DeviceExpired()) return ExpireDevice();
            if (clock.GetElapsedTime(_lastDevicePoll) < DevicePollInterval)
                return new(SessionAction.PollTooSoon);
            _lastDevicePoll = clock.GetTimestamp();
        }

        var result = await accounts.PollDeviceAsync(device, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        AccountSession? session = null;
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            if (DeviceExpired()) return ExpireDevice();
            if (result is ProtocolResult<DevicePollReply>.Success success)
            {
                if (success.Value.State == DevicePollState.ExpiredOrDenied) return ExpireDevice();
                if (success.Value.State == DevicePollState.Pending)
                {
                    _failure = null;
                    return new(SessionAction.DevicePending);
                }
                session = success.Value.Session;
                if (session is null)
                {
                    Clear(SessionState.SignedOut);
                    _failure = ProtocolFailure.InvalidResponse;
                    return new(SessionAction.Failed, _failure);
                }
            }
            else
            {
                var reason = FailureOf(result);
                if (reason is ProtocolFailure.ExpiredOrDenied or ProtocolFailure.Unauthorized or ProtocolFailure.Forbidden)
                    return ExpireDevice();
                _failure = reason;
                return new(SessionAction.Failed, reason);
            }
        }
        return await EstablishAsync(epoch, session!, null, ct).ConfigureAwait(false);
    }, token);

    // Assumes the local state lock is held.
    private bool DeviceExpired() => clock.GetElapsedTime(_deviceAt) >= DeviceLifetime ||
        clock.GetElapsedTime(_deviceAt) < TimeSpan.Zero;

    private SessionOutcome ExpireDevice()
    {
        Clear(SessionState.SignedOut);
        _failure = ProtocolFailure.ExpiredOrDenied;
        return new(SessionAction.Failed, _failure);
    }

    /// <summary>Explicit restoration from a trusted credential source. A token alone grants nothing.</summary>
    public Task<SessionOutcome> RestoreAsync(string bearer, CancellationToken token = default) =>
        RunAsync(async (epoch, ct) =>
        {
            lock (_gate)
            {
                if (_epoch != epoch) return new(SessionAction.Superseded);
                if (_token is not null || !ValidBearer(bearer)) return new(SessionAction.Failed, ProtocolFailure.InvalidRequest);
                if (!ClearSavedLocked()) return StorageFailure();
                Clear(SessionState.Unverified);
            }
            var result = await accounts.RestoreAsync(bearer, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (result is ProtocolResult<AccountSession>.Success success)
                return await EstablishAsync(epoch, success.Value, bearer, ct).ConfigureAwait(false);
            return SetFailure(epoch, FailureOf(result), preserveSession: false);
        }, token);

    /// <summary>Explicit restore only: caller opts in; live identity and permission proof
    /// are required again. No background auto-login, and no saved profile hydration.</summary>
    public Task<SessionOutcome> RestoreSavedSessionAsync(CancellationToken token = default) =>
        RunAsync(async (epoch, ct) =>
        {
            string? bearer;
            lock (_gate)
            {
                if (_epoch != epoch) return new(SessionAction.Superseded);
                if (_token is not null) return new(SessionAction.Failed, ProtocolFailure.InvalidRequest);
                if (vault is null || _storageBlocked) return StorageFailure();
                var read = vault.Read();
                if (read is not ProtocolResult<StoredSessionToken>.Success saved)
                {
                    _savedState = SavedSessionState.Unavailable;
                    _storageBlocked = true;
                    return StorageFailure();
                }
                bearer = saved.Value.Value;
                _savedState = bearer is null ? SavedSessionState.NotSaved : SavedSessionState.Saved;
                if (bearer is null) return new(SessionAction.Failed, ProtocolFailure.InvalidRequest);
                if (!ValidBearer(bearer))
                {
                    _ = ClearSavedLocked();
                    return new(SessionAction.Failed, ProtocolFailure.InvalidResponse);
                }
                Clear(SessionState.Unverified);
            }
            var restored = await accounts.RestoreAsync(bearer, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (restored is not ProtocolResult<AccountSession>.Success success)
                return SetFailure(epoch, FailureOf(restored), preserveSession: false);
            SessionOutcome result;
            try { result = await EstablishAsync(epoch, success.Value, bearer, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                lock (_gate)
                {
                    if (_epoch == epoch && _token is not null && !string.Equals(_token, bearer, StringComparison.Ordinal))
                        _ = ClearSavedLocked();
                }
                throw;
            }
            lock (_gate)
            {
                if (_epoch != epoch) return new(SessionAction.Superseded);
                // If the server rotated the credential, a failed permission check may
                // not leave the previous token on disk as an alternate saved session.
                if (_token is not null && !string.Equals(_token, bearer, StringComparison.Ordinal))
                {
                    if (result.Action == SessionAction.Completed) return SaveCurrentLocked();
                    if (!ClearSavedLocked()) return StorageFailure();
                }
                return result;
            }
        }, token);

    /// <summary>Remembering a session is a separate user action after online verification.
    /// All disk writes share the epoch lock with sign-out, so late work cannot resurrect a token.</summary>
    public Task<SessionOutcome> SaveCurrentSessionAsync(CancellationToken token = default) =>
        RunAsync((epoch, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate)
                return Task.FromResult(_epoch != epoch ? new SessionOutcome(SessionAction.Superseded) : SaveCurrentLocked());
        }, token);

    /// <summary>Removes a saved credential while retaining a currently verified in-memory session.</summary>
    public Task<SessionOutcome> ForgetSavedSessionAsync(CancellationToken token = default) =>
        RunAsync((epoch, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate)
                return Task.FromResult(_epoch != epoch ? new SessionOutcome(SessionAction.Superseded) :
                    ClearSavedLocked() ? new SessionOutcome(SessionAction.Completed) : StorageFailure());
        }, token);

    private SessionOutcome SaveCurrentLocked()
    {
        if (vault is null || _storageBlocked) return StorageFailure();
        if (_state != SessionState.SignedIn || _token is null || !PermissionIsFresh())
            return new(SessionAction.Failed, ProtocolFailure.Forbidden);
        if (vault.Save(_token) is ProtocolResult<Acknowledgement>.Success)
        {
            _savedState = SavedSessionState.Saved;
            return new(SessionAction.Completed);
        }
        // A failed replacement may have left an obsolete token. Clear if possible.
        _ = ClearSavedLocked();
        return StorageFailure();
    }

    private bool ClearSavedLocked()
    {
        if (vault is null) return true;
        bool cleared = vault.Clear() is ProtocolResult<Acknowledgement>.Success;
        _storageBlocked = !cleared;
        _savedState = cleared ? SavedSessionState.NotSaved : SavedSessionState.Unavailable;
        return cleared;
    }

    private static SessionOutcome StorageFailure() => new(SessionAction.Failed, ProtocolFailure.SessionStorageUnavailable);

    /// <summary>Revokes prior permission before requesting new proof, not after a failed request.</summary>
    public Task<SessionOutcome> RefreshPermissionAsync(CancellationToken token = default) =>
        RunAsync(async (epoch, ct) =>
        {
            string? bearer;
            lock (_gate)
            {
                if (_epoch != epoch) return new(SessionAction.Superseded);
                bearer = _token;
                _permissionAt = null;
                _tester = false;
                if (bearer is not null) _state = SessionState.Unverified;
            }
            return bearer is null
                ? new(SessionAction.Failed, ProtocolFailure.InvalidRequest)
                : await CheckPermissionAsync(epoch, bearer, ct).ConfigureAwait(false);
        }, token);

    /// <summary>Password-reset request is always initiated explicitly. It does not change
    /// local session state, store an email address, or automatically send another request.</summary>
    public Task<SessionOutcome> ForgotPasswordAsync(string email, CancellationToken token = default) =>
        RunAsync(async (epoch, ct) =>
        {
            var result = await accounts.ForgotPasswordAsync(email, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (_epoch != epoch) return new(SessionAction.Superseded);
                return result is ProtocolResult<Acknowledgement>.Success
                    ? new(SessionAction.Completed) : new(SessionAction.Failed, FailureOf(result));
            }
        }, token);

    /// <summary>Requests one scoped handoff. The session bearer never enters a URL or UI state,
    /// and the controller never opens the response URL. A stale result is discarded.</summary>
    public Task<ProtocolResult<WebHandoffLink>> RequestHandoffAsync(string route, CancellationToken token = default) =>
        RequestAccountCapabilityAsync((bearer, ct) => accounts.HandoffAsync(route, bearer, ct), token);

    /// <summary>Requests a scoped standalone-application sign-in code, not the long-lived bearer.
    /// The caller must explicitly initiate it; approved toolkit IDs are checked by the protocol.</summary>
    public Task<ProtocolResult<AppSignInCode>> RequestAppCodeAsync(string toolId, CancellationToken token = default) =>
        RequestAccountCapabilityAsync((bearer, ct) => accounts.AppCodeAsync(toolId, bearer, ct), token);

    private async Task<ProtocolResult<T>> RequestAccountCapabilityAsync<T>(
        Func<string, CancellationToken, Task<ProtocolResult<T>>> work, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        long epoch;
        string bearer;
        lock (_gate)
        {
            if (_busy || _signingOut) return new ProtocolResult<T>.Failure(ProtocolFailure.InvalidRequest);
            if (_token is null || !HasFreshPermission())
                return new ProtocolResult<T>.Failure(ProtocolFailure.Forbidden);
            _busy = true;
            epoch = _epoch;
            bearer = _token;
        }
        try
        {
            var result = await work(bearer, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (_epoch != epoch || !HasFreshPermission())
                    return new ProtocolResult<T>.Failure(ProtocolFailure.Forbidden);
                // A revoked token or permission cannot authorize future app codes/handoffs.
                if (result is ProtocolResult<T>.Failure fail &&
                    fail.Code is (ProtocolFailure.Unauthorized or ProtocolFailure.Forbidden))
                {
                    Clear(SessionState.SignedOut);
                    _ = ClearSavedLocked();
                    _failure = fail.Code;
                }
                else if (result is ProtocolResult<T>.Failure outage && IsUnavailable(outage.Code))
                {
                    _permissionAt = null;
                    _tester = false;
                    _state = SessionState.Offline;
                    _failure = outage.Code;
                }
                return result;
            }
        }
        finally { lock (_gate) _busy = false; }
    }

    /// <summary>Local sign-out happens before networking. A failed server revocation is
    /// explicitly reported; no stale login response can restore the local session.</summary>
    public async Task<SessionOutcome> LogoutAsync(CancellationToken token = default)
    {
        string? bearer;
        bool cleared, revocationUncertain = false;
        lock (_gate)
        {
            if (_signingOut) return new(SessionAction.Busy);
            _signingOut = true;
            _epoch++;
            bearer = _token;
            // A restore may be in flight before it establishes _token. Read the saved token
            // solely for explicit revocation, never to grant local access.
            if (bearer is null && vault is not null)
            {
                if (_storageBlocked) revocationUncertain = true;
                else if (vault.Read() is ProtocolResult<StoredSessionToken>.Success saved)
                {
                    bearer = ValidBearer(saved.Value.Value) ? saved.Value.Value : null;
                    revocationUncertain = saved.Value.Value is not null && bearer is null;
                }
                else revocationUncertain = true;
            }
            Clear(SessionState.SignedOut);
            cleared = ClearSavedLocked();
        }
        try
        {
            if (bearer is null) return cleared && !revocationUncertain ? new(SessionAction.Completed) : StorageFailure();
            token.ThrowIfCancellationRequested();
            var result = await accounts.LogoutAsync(bearer, token).ConfigureAwait(false);
            if (!cleared) return StorageFailure();
            return result is ProtocolResult<Acknowledgement>.Success
                ? new(SessionAction.Completed) : new(SessionAction.Failed, FailureOf(result));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        { return cleared ? new(SessionAction.Cancelled) : StorageFailure(); }
        finally { lock (_gate) _signingOut = false; }
    }

    private async Task<SessionOutcome> EstablishAsync(long epoch, AccountSession session, string? fallback, CancellationToken ct)
    {
        string? bearer = session.Token ?? fallback;
        if (!ValidBearer(bearer) || string.IsNullOrWhiteSpace(session.User.Id) || string.IsNullOrWhiteSpace(session.User.Email))
            return SetFailure(epoch, ProtocolFailure.InvalidResponse, preserveSession: false);
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            _token = bearer;
            _identity = session.User;
            _challenge = null;
            _device = null;
            _state = SessionState.Unverified;
            _failure = null;
            _permissionAt = null;
            _tester = false;
        }
        return await CheckPermissionAsync(epoch, bearer!, ct).ConfigureAwait(false);
    }

    private async Task<SessionOutcome> CheckPermissionAsync(long epoch, string bearer, CancellationToken ct)
    {
        var result = await accounts.PermissionAsync(bearer, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (result is not ProtocolResult<ToolkitPermission>.Success success)
            return SetFailure(epoch, FailureOf(result), preserveSession: true);
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            _permissionAt = clock.GetTimestamp();
            _tester = success.Value.IsTester;
            _state = SessionState.SignedIn;
            _failure = null;
            return new(SessionAction.Completed);
        }
    }

    private SessionOutcome SetFailure(long epoch, ProtocolFailure reason, bool preserveSession)
    {
        lock (_gate)
        {
            if (_epoch != epoch) return new(SessionAction.Superseded);
            _permissionAt = null;
            _tester = false;
            if (!preserveSession || (_token is not null && reason is (ProtocolFailure.Unauthorized or ProtocolFailure.Forbidden)))
            {
                Clear(SessionState.SignedOut);
                if (reason is ProtocolFailure.Unauthorized or ProtocolFailure.Forbidden) _ = ClearSavedLocked();
            }
            if (_token is not null)
                _state = IsUnavailable(reason) ? SessionState.Offline : SessionState.Unverified;
            else if (_challenge is null && IsUnavailable(reason))
                _state = SessionState.Offline;
            _failure = reason;
            return new(SessionAction.Failed, reason);
        }
    }

    private async Task<SessionOutcome> RunAsync(Func<long, CancellationToken, Task<SessionOutcome>> work, CancellationToken token)
    {
        if (token.IsCancellationRequested) return new(SessionAction.Cancelled);
        long epoch;
        lock (_gate)
        {
            if (_busy || _signingOut) return new(SessionAction.Busy);
            _busy = true;
            epoch = _epoch;
        }
        try { return await work(epoch, token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(SessionAction.Cancelled); }
        finally { lock (_gate) _busy = false; }
    }

    private void Clear(SessionState state)
    {
        _token = null;
        _identity = null;
        _challenge = null;
        _device = null;
        _deviceAt = _lastDevicePoll = 0;
        _permissionAt = null;
        _tester = false;
        _failure = null;
        _state = state;
    }

    private bool PermissionIsFresh() => _permissionAt is long at &&
        clock.GetElapsedTime(at) is var elapsed && elapsed >= TimeSpan.Zero && elapsed < PermissionLifetime;
    private bool HasFreshPermission() => _tester && _state == SessionState.SignedIn && PermissionIsFresh();
    private static bool IsUnavailable(ProtocolFailure reason) =>
        reason is ProtocolFailure.NetworkUnavailable or ProtocolFailure.TimedOut or ProtocolFailure.ServiceUnavailable;
    private static bool ValidBearer(string? bearer) => bearer is { Length: > 0 and <= 8192 } &&
        bearer.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or '+' or '/' or '=');
    private static ProtocolFailure FailureOf<T>(ProtocolResult<T> result) =>
        result is ProtocolResult<T>.Failure failure ? failure.Code : ProtocolFailure.InvalidResponse;
}
