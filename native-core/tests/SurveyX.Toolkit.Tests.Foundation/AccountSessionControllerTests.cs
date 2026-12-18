using System.Text;
using System.Text.Json;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class AccountSessionControllerTests
{
    private const string Session = """{"user":{"id":"fixture-user","email":"test@example.invalid","name":"Fixture"},"token":"fixture-token"}""";
    private const string IdentityOnly = """{"user":{"id":"fixture-user","email":"test@example.invalid","name":"Fixture"}}""";
    private sealed class Transport(Func<WebsiteOperation, string?, CancellationToken, Task<WebsiteReply>> send) : IWebsiteTransport
    {
        public Task<WebsiteReply> SendAsync(WebsiteOperation operation, JsonElement? body = null,
            string? bearerToken = null, CancellationToken cancellationToken = default) => send(operation, bearerToken, cancellationToken);
    }

    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan elapsed) => _ticks += elapsed.Ticks;
    }

    private static WebsiteReply Reply(int status, string json = "{}") => WebsiteReply.Response(status, Encoding.UTF8.GetBytes(json));
    private static AccountSessionController Create(Func<WebsiteOperation, string?, WebsiteReply> send, TimeProvider? clock = null, IAccountTokenVault? vault = null) =>
        new(new WebsiteAccountGateway(new Transport((op, bearer, _) => Task.FromResult(send(op, bearer)))), clock ?? TimeProvider.System, vault);
    private static CancellationToken CT => TestContext.Current.CancellationToken;

    [Fact]
    public async Task IdentityAndTokenAreNotPermissionAndPositiveProofExpires()
    {
        var clock = new Clock();
        var controller = Create((op, bearer) => op switch
        {
            WebsiteOperation.Login => Reply(200, Session),
            WebsiteOperation.ToolkitMe when bearer == "fixture-token" => Reply(200, """{"tester":true}"""),
            _ => throw new InvalidOperationException()
        }, clock);
        Assert.Equal(AccountAccess.Anonymous, (await controller.GetStatusAsync(CT)).Access);
        Assert.Equal(SessionAction.Completed, (await controller.LoginAsync("test@example.invalid", "synthetic", CT)).Action);
        Assert.True(controller.View.TesterAuthorized);
        Assert.Equal(AccountAccess.Authorized, (await controller.GetStatusAsync(CT)).Access);
        Assert.DoesNotContain("fixture-token", controller.View.ToString());
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(AccountAccess.Unknown, (await controller.GetStatusAsync(CT)).Access);
    }

    [Fact]
    public async Task SignedInNonTesterHasIdentityButCannotUseRestrictedFeatures()
    {
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.Login => Reply(200, Session),
            WebsiteOperation.ToolkitMe => Reply(200, """{"tester":false}"""),
            _ => throw new InvalidOperationException()
        });
        Assert.Equal(SessionAction.Completed, (await controller.LoginAsync("test@example.invalid", "synthetic", CT)).Action);
        Assert.Equal(SessionState.SignedIn, controller.View.State);
        Assert.NotNull(controller.View.Identity);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(AccountAccess.Denied, (await controller.GetStatusAsync(CT)).Access);
    }

    [Fact]
    public async Task FailedPermissionRefreshRevokesPriorAccessImmediately()
    {
        int checks = 0;
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.Login => Reply(200, Session),
            WebsiteOperation.ToolkitMe => ++checks == 1 ? Reply(200, """{"tester":true}""") : WebsiteReply.Failed(ProtocolFailure.TimedOut),
            _ => throw new InvalidOperationException()
        });
        await controller.LoginAsync("test@example.invalid", "synthetic", CT);
        Assert.True(controller.View.TesterAuthorized);
        Assert.Equal(SessionAction.Failed, (await controller.RefreshPermissionAsync(CT)).Action);
        Assert.Equal(SessionState.Offline, controller.View.State);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(AccountAccess.Offline, (await controller.GetStatusAsync(CT)).Access);
    }

    [Fact]
    public async Task UnauthorizedRefreshClearsAccountAndBearer()
    {
        int checks = 0;
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.Login => Reply(200, Session),
            WebsiteOperation.ToolkitMe => ++checks == 1 ? Reply(200, """{"tester":true}""") : Reply(401),
            _ => throw new InvalidOperationException()
        });
        await controller.LoginAsync("test@example.invalid", "synthetic", CT);
        Assert.Equal(SessionAction.Failed, (await controller.RefreshPermissionAsync(CT)).Action);
        Assert.Equal(SessionState.SignedOut, controller.View.State);
        Assert.Null(controller.View.Identity);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(ProtocolFailure.InvalidRequest, (await controller.RefreshPermissionAsync(CT)).Failure);
    }

    [Fact]
    public async Task RestoreRequiresOnlineIdentityAndSeparatePermissionProof()
    {
        int called = 0;
        var controller = Create((op, bearer) =>
        {
            Assert.Equal("fixture-token", bearer);
            called++;
            return op switch
            {
                WebsiteOperation.AccountMe => Reply(200, IdentityOnly),
                WebsiteOperation.ToolkitMe => Reply(200, """{"tester":true}"""),
                _ => throw new InvalidOperationException()
            };
        });
        Assert.Equal(SessionAction.Completed, (await controller.RestoreAsync("fixture-token", CT)).Action);
        Assert.True(controller.View.TesterAuthorized);
        Assert.Equal(2, called);
    }

    [Fact]
    public async Task CachedTokenCannotAuthorizeWhenRestoreIsOffline()
    {
        var controller = Create((op, _) => op == WebsiteOperation.AccountMe
            ? WebsiteReply.Failed(ProtocolFailure.NetworkUnavailable) : throw new InvalidOperationException());
        Assert.Equal(SessionAction.Failed, (await controller.RestoreAsync("fixture-token", CT)).Action);
        Assert.Equal(SessionState.Offline, controller.View.State);
        Assert.Null(controller.View.Identity);
        Assert.False(controller.View.TesterAuthorized);
    }

    [Fact]
    public async Task VerificationRetainsChallengeForRetryButNeverGrantsEarlyAccess()
    {
        int attempts = 0;
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.Login => Reply(403, """{"verifyRequired":true,"challenge":"fixture","sentTo":"test@example.invalid"}"""),
            WebsiteOperation.VerifyEmail => ++attempts == 1 ? Reply(403) : Reply(200, Session),
            WebsiteOperation.ResendVerification => Reply(200),
            WebsiteOperation.ToolkitMe => Reply(200, """{"tester":true}"""),
            _ => throw new InvalidOperationException()
        });
        Assert.Equal(SessionAction.VerificationRequired, (await controller.LoginAsync("test@example.invalid", "synthetic", CT)).Action);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(SessionAction.Failed, (await controller.VerifyAsync("000000", CT)).Action);
        Assert.Equal(SessionState.VerificationRequired, controller.View.State);
        Assert.Equal(SessionAction.VerificationRequired, (await controller.ResendAsync(CT)).Action);
        Assert.Equal(SessionAction.Completed, (await controller.VerifyAsync("123456", CT)).Action);
        Assert.True(controller.View.TesterAuthorized);
        Assert.Null(controller.View.VerificationDestination);
    }

    [Fact]
    public async Task LogoutStaysLocalEvenWhenRemoteRevocationFails()
    {
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.Login => Reply(200, Session),
            WebsiteOperation.ToolkitMe => Reply(200, """{"tester":true}"""),
            WebsiteOperation.Logout => WebsiteReply.Failed(ProtocolFailure.NetworkUnavailable),
            _ => throw new InvalidOperationException()
        });
        await controller.LoginAsync("test@example.invalid", "synthetic", CT);
        var result = await controller.LogoutAsync(CT);
        Assert.Equal(SessionAction.Failed, result.Action);
        Assert.Equal(ProtocolFailure.NetworkUnavailable, result.Failure);
        Assert.Equal(SessionState.SignedOut, controller.View.State);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Null(controller.View.Identity);
    }

    [Fact]
    public async Task LateLoginCannotRestoreSessionAfterLogoutAndConcurrentLoginIsRejected()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new AccountSessionController(new WebsiteAccountGateway(new Transport(async (op, _, ct) =>
        {
            Assert.Equal(WebsiteOperation.Login, op);
            started.SetResult();
            await release.Task.WaitAsync(ct);
            return Reply(200, Session);
        })), TimeProvider.System);
        var pending = controller.LoginAsync("test@example.invalid", "synthetic", CT);
        try
        {
            await started.Task.WaitAsync(CT);
            Assert.Equal(SessionAction.Busy, (await controller.LoginAsync("test@example.invalid", "synthetic", CT)).Action);
            Assert.Equal(SessionAction.Completed, (await controller.LogoutAsync(CT)).Action);
        }
        finally { release.TrySetResult(); }
        Assert.Equal(SessionAction.Superseded, (await pending).Action);
        Assert.Equal(SessionState.SignedOut, controller.View.State);
        Assert.Null(controller.View.Identity);
        Assert.False(controller.View.TesterAuthorized);
    }

    [Fact]
    public async Task PermissionInFlightNeverGrantsAccessAndLateProofIsIgnored()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new AccountSessionController(new WebsiteAccountGateway(new Transport(async (op, _, ct) =>
        {
            if (op == WebsiteOperation.Login) return Reply(200, Session);
            if (op == WebsiteOperation.Logout) return Reply(204, "");
            Assert.Equal(WebsiteOperation.ToolkitMe, op);
            started.SetResult();
            await release.Task.WaitAsync(ct);
            return Reply(200, """{"tester":true}""");
        })), TimeProvider.System);
        var pending = controller.LoginAsync("test@example.invalid", "synthetic", CT);
        try
        {
            await started.Task.WaitAsync(CT);
            Assert.Equal(SessionState.Unverified, controller.View.State);
            Assert.False(controller.View.TesterAuthorized);
            Assert.Equal(SessionAction.Completed, (await controller.LogoutAsync(CT)).Action);
        }
        finally { release.TrySetResult(); }
        Assert.Equal(SessionAction.Superseded, (await pending).Action);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(SessionState.SignedOut, controller.View.State);
    }

    [Fact]
    public async Task BrowserDevicePollIsRateLimitedAndRequiresPermission()
    {
        int polls = 0;
        var clock = new Clock();
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.DeviceStart => Reply(200, """{"code":"TEST123","poll":"fixture-poll-secret","url":"/link"}"""),
            WebsiteOperation.DevicePoll => ++polls == 1 ? Reply(200, """{"state":"pending"}""") : Reply(200, Session),
            WebsiteOperation.ToolkitMe => Reply(200, """{"tester":true}"""),
            _ => throw new InvalidOperationException()
        }, clock);
        Assert.Equal(SessionAction.DevicePending, (await controller.StartDeviceAsync(CT)).Action);
        Assert.Equal("TEST123", controller.View.Device!.Code);
        Assert.DoesNotContain("fixture-poll-secret", controller.View.ToString());
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(SessionAction.PollTooSoon, (await controller.PollDeviceAsync(CT)).Action);
        Assert.Equal(0, polls);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(SessionAction.DevicePending, (await controller.PollDeviceAsync(CT)).Action);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(SessionAction.PollTooSoon, (await controller.PollDeviceAsync(CT)).Action);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(SessionAction.Completed, (await controller.PollDeviceAsync(CT)).Action);
        Assert.True(controller.View.TesterAuthorized);
        Assert.Null(controller.View.Device);
        Assert.Equal(2, polls);
    }

    [Fact]
    public async Task ExpiredDeviceChallengeDoesNotSendAnotherRequest()
    {
        var clock = new Clock();
        var controller = Create((op, _) => op == WebsiteOperation.DeviceStart
            ? Reply(200, """{"code":"TEST123","poll":"fixture","url":"/link"}""")
            : throw new InvalidOperationException("Expired challenge must not poll"), clock);
        await controller.StartDeviceAsync(CT);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(controller.View.Device);
        Assert.Equal(ProtocolFailure.ExpiredOrDenied, (await controller.PollDeviceAsync(CT)).Failure);
        Assert.Equal(SessionState.SignedOut, controller.View.State);
    }

    [Fact]
    public async Task ServerDeniedDeviceChallengeClearsPrompt()
    {
        var clock = new Clock();
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.DeviceStart => Reply(200, """{"code":"TEST123","poll":"fixture","url":"/link"}"""),
            WebsiteOperation.DevicePoll => Reply(200, """{"state":"denied"}"""),
            _ => throw new InvalidOperationException()
        }, clock);
        await controller.StartDeviceAsync(CT);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(ProtocolFailure.ExpiredOrDenied, (await controller.PollDeviceAsync(CT)).Failure);
        Assert.Null(controller.View.Device);
        Assert.False(controller.View.TesterAuthorized);
    }

    [Fact]
    public async Task DeviceChallengeLocalCancellationDoesNotPollOrExposeSecret()
    {
        var controller = Create((op, _) => op == WebsiteOperation.DeviceStart
            ? Reply(200, """{"code":"TEST123","poll":"fixture","url":"/link"}""")
            : throw new InvalidOperationException());
        await controller.StartDeviceAsync(CT);
        Assert.Equal(SessionAction.Completed, (await controller.LogoutAsync(CT)).Action);
        Assert.Null(controller.View.Device);
        Assert.Equal(SessionState.SignedOut, controller.View.State);
        Assert.Equal(ProtocolFailure.InvalidRequest, (await controller.PollDeviceAsync(CT)).Failure);
    }

    [Fact]
    public async Task AppCodeAndHandoffRequireFreshTesterProof()
    {
        var clock = new Clock();
        int capabilityCalls = 0;
        var controller = Create((op, bearer) =>
        {
            if (op == WebsiteOperation.Login) return Reply(200, Session);
            Assert.Equal("fixture-token", bearer);
            if (op == WebsiteOperation.ToolkitMe) return Reply(200, """{"tester":true}""");
            capabilityCalls++;
            return op switch
            {
                WebsiteOperation.AppCode => Reply(200, """{"code":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}"""),
                WebsiteOperation.Handoff => Reply(200, """{"url":"https://www.surveyxdigital.com/api/toolkit/handoff?code=fixture"}"""),
                _ => throw new InvalidOperationException()
            };
        }, clock);
        Assert.Equal(ProtocolFailure.Forbidden, Assert.IsType<ProtocolResult<AppSignInCode>.Failure>(
            await controller.RequestAppCodeAsync("excel-to-kml", CT)).Code);
        Assert.Equal(0, capabilityCalls);
        await controller.LoginAsync("test@example.invalid", "synthetic", CT);
        Assert.IsType<ProtocolResult<AppSignInCode>.Success>(await controller.RequestAppCodeAsync("excel-to-kml", CT));
        Assert.IsType<ProtocolResult<WebHandoffLink>.Success>(await controller.RequestHandoffAsync("/app", CT));
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(ProtocolFailure.Forbidden, Assert.IsType<ProtocolResult<WebHandoffLink>.Failure>(
            await controller.RequestHandoffAsync("/app", CT)).Code);
        Assert.Equal(2, capabilityCalls);
    }

    [Fact]
    public async Task AccountCapabilityRevocationClearsSession()
    {
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.Login => Reply(200, Session),
            WebsiteOperation.ToolkitMe => Reply(200, """{"tester":true}"""),
            WebsiteOperation.AppCode => Reply(401),
            _ => throw new InvalidOperationException()
        });
        await controller.LoginAsync("test@example.invalid", "synthetic", CT);
        Assert.Equal(ProtocolFailure.Unauthorized, Assert.IsType<ProtocolResult<AppSignInCode>.Failure>(
            await controller.RequestAppCodeAsync("excel-to-kml", CT)).Code);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(SessionState.SignedOut, controller.View.State);
    }

    [Fact]
    public async Task LateCapabilityAfterLogoutIsNeverReturnedToUi()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new AccountSessionController(new WebsiteAccountGateway(new Transport(async (op, _, ct) =>
        {
            if (op == WebsiteOperation.Login) return Reply(200, Session);
            if (op == WebsiteOperation.ToolkitMe) return Reply(200, """{"tester":true}""");
            if (op == WebsiteOperation.Logout) return Reply(204, "");
            Assert.Equal(WebsiteOperation.AppCode, op);
            started.SetResult();
            await release.Task.WaitAsync(ct);
            return Reply(200, """{"code":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}""");
        })), TimeProvider.System);
        await controller.LoginAsync("test@example.invalid", "synthetic", CT);
        var pending = controller.RequestAppCodeAsync("excel-to-kml", CT);
        try
        {
            await started.Task.WaitAsync(CT);
            Assert.Equal(SessionAction.Completed, (await controller.LogoutAsync(CT)).Action);
        }
        finally { release.TrySetResult(); }
        Assert.Equal(ProtocolFailure.Forbidden, Assert.IsType<ProtocolResult<AppSignInCode>.Failure>(await pending).Code);
        Assert.False(controller.View.TesterAuthorized);
    }

    [Fact]
    public async Task PasswordResetDoesNotSigninOrPersistEmail()
    {
        var controller = Create((op, bearer) =>
        {
            Assert.Equal(WebsiteOperation.ForgotPassword, op);
            Assert.Null(bearer);
            return Reply(204, "");
        });
        Assert.Equal(SessionAction.Completed, (await controller.ForgotPasswordAsync("test@example.invalid", CT)).Action);
        Assert.Equal(SessionState.SignedOut, controller.View.State);
        Assert.Null(controller.View.Identity);
        Assert.False(controller.View.TesterAuthorized);
    }

    private sealed class Vault(string? initial = null) : IAccountTokenVault
    {
        public string? Value { get; set; } = initial;
        public int Reads, Saves, Clears;
        public bool FailSave, FailClear, FailRead;
        public ProtocolResult<StoredSessionToken> Read()
        {
            Reads++;
            return FailRead ? new ProtocolResult<StoredSessionToken>.Failure(ProtocolFailure.SessionStorageUnavailable)
                : new ProtocolResult<StoredSessionToken>.Success(new(Value));
        }
        public ProtocolResult<Acknowledgement> Save(string token)
        {
            Saves++;
            if (FailSave) return new ProtocolResult<Acknowledgement>.Failure(ProtocolFailure.SessionStorageUnavailable);
            Value = token;
            return new ProtocolResult<Acknowledgement>.Success(Acknowledgement.Accepted);
        }
        public ProtocolResult<Acknowledgement> Clear()
        {
            Clears++;
            if (FailClear) return new ProtocolResult<Acknowledgement>.Failure(ProtocolFailure.SessionStorageUnavailable);
            Value = null;
            return new ProtocolResult<Acknowledgement>.Success(Acknowledgement.Accepted);
        }
    }

    [Fact]
    public async Task ExplicitRememberOnlyAfterFreshVerificationAndLogoutClearsIt()
    {
        var vault = new Vault("old-token");
        var clock = new Clock();
        var controller = Create((op, bearer) => op switch
        {
            WebsiteOperation.Login when vault.Value is null => Reply(200, Session),
            WebsiteOperation.ToolkitMe when bearer == "fixture-token" => Reply(200, """{"tester":true}"""),
            WebsiteOperation.Logout when vault.Value is null && bearer == "fixture-token" => Reply(204, ""),
            _ => throw new InvalidOperationException()
        }, clock, vault);
        Assert.Equal(0, vault.Reads);
        Assert.Equal(0, vault.Saves);
        Assert.Equal(SessionAction.Completed, (await controller.LoginAsync("test@example.invalid", "synthetic", CT)).Action);
        Assert.Null(vault.Value);
        Assert.Equal(0, vault.Saves);
        Assert.Equal(SessionAction.Completed, (await controller.SaveCurrentSessionAsync(CT)).Action);
        Assert.Equal("fixture-token", vault.Value);
        Assert.Equal(SavedSessionState.Saved, controller.View.SavedSession);
        Assert.DoesNotContain("fixture-token", controller.View.ToString());
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(ProtocolFailure.Forbidden, (await controller.SaveCurrentSessionAsync(CT)).Failure);
        Assert.Equal(1, vault.Saves);
        Assert.Equal(SessionAction.Completed, (await controller.LogoutAsync(CT)).Action);
        Assert.Null(vault.Value);
        Assert.Equal(SavedSessionState.NotSaved, controller.View.SavedSession);
        Assert.False(controller.View.TesterAuthorized);
    }

    [Fact]
    public async Task ExplicitRestoreChecksIdentityThenPermissionWithoutHydratingCachedPrivilege()
    {
        var vault = new Vault("fixture-token");
        int checks = 0;
        var controller = Create((op, bearer) =>
        {
            Assert.Equal("fixture-token", bearer);
            checks++;
            return op switch
            {
                WebsiteOperation.AccountMe => Reply(200, IdentityOnly),
                WebsiteOperation.ToolkitMe => Reply(200, """{"tester":false}"""),
                _ => throw new InvalidOperationException()
            };
        }, vault: vault);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(0, vault.Reads);
        Assert.Equal(SessionAction.Completed, (await controller.RestoreSavedSessionAsync(CT)).Action);
        Assert.Equal(2, checks);
        Assert.False(controller.View.TesterAuthorized);
        Assert.True(controller.View.PermissionFresh);
        Assert.Equal(SavedSessionState.Saved, controller.View.SavedSession);
        Assert.Equal("fixture-token", vault.Value);
    }

    [Fact]
    public async Task OfflineRestoreNeverAuthorizesAndKeepsSavedTokenForExplicitRetry()
    {
        var vault = new Vault("fixture-token");
        var controller = Create((op, _) => op == WebsiteOperation.AccountMe
            ? WebsiteReply.Failed(ProtocolFailure.NetworkUnavailable) : throw new InvalidOperationException(), vault: vault);
        Assert.Equal(SessionAction.Failed, (await controller.RestoreSavedSessionAsync(CT)).Action);
        Assert.Null(controller.View.Identity);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal("fixture-token", vault.Value);
    }

    [Fact]
    public async Task RevokedSavedTokenIsCleared()
    {
        var vault = new Vault("fixture-token");
        var controller = Create((op, _) => op == WebsiteOperation.AccountMe ? Reply(401) : throw new InvalidOperationException(), vault: vault);
        Assert.Equal(ProtocolFailure.Unauthorized, (await controller.RestoreSavedSessionAsync(CT)).Failure);
        Assert.Null(vault.Value);
        Assert.False(controller.View.TesterAuthorized);
    }

    [Fact]
    public async Task FailedSavedTokenRemovalBlocksRestoreUntilExplicitForgetSucceeds()
    {
        var vault = new Vault("fixture-token") { FailClear = true };
        int calls = 0;
        var controller = Create((op, _) =>
        {
            calls++;
            return op == WebsiteOperation.Logout ? Reply(204, "") : throw new InvalidOperationException();
        }, vault: vault);
        Assert.Equal(ProtocolFailure.SessionStorageUnavailable, (await controller.LogoutAsync(CT)).Failure);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(SavedSessionState.Unavailable, controller.View.SavedSession);
        Assert.Equal(ProtocolFailure.SessionStorageUnavailable, (await controller.RestoreSavedSessionAsync(CT)).Failure);
        Assert.Equal(1, calls);
        vault.FailClear = false;
        Assert.Equal(SessionAction.Completed, (await controller.ForgetSavedSessionAsync(CT)).Action);
        Assert.Null(vault.Value);
        Assert.Equal(SavedSessionState.NotSaved, controller.View.SavedSession);
    }

    [Fact]
    public async Task NewAccountDoesNotContactServerIfPriorSavedTokenCannotBeCleared()
    {
        var vault = new Vault("other-user") { FailClear = true };
        var controller = Create((_, _) => throw new InvalidOperationException("No network request allowed"), vault: vault);
        Assert.Equal(ProtocolFailure.SessionStorageUnavailable, (await controller.LoginAsync("test@example.invalid", "fixture", CT)).Failure);
        Assert.False(controller.View.TesterAuthorized);
    }

    [Fact]
    public async Task RotatedTokenIsPersistedOnlyAfterFreshPermission()
    {
        var vault = new Vault("previous-session");
        var controller = Create((op, bearer) => op switch
        {
            WebsiteOperation.AccountMe when bearer == "previous-session" => Reply(200, Session),
            WebsiteOperation.ToolkitMe when bearer == "fixture-token" => Reply(200, """{"tester":true}"""),
            _ => throw new InvalidOperationException()
        }, vault: vault);
        Assert.Equal(SessionAction.Completed, (await controller.RestoreSavedSessionAsync(CT)).Action);
        Assert.Equal("fixture-token", vault.Value);
        Assert.Equal(1, vault.Saves);
    }

    [Fact]
    public async Task LateRestoreAfterSignoutCannotWriteOrAuthorize()
    {
        var vault = new Vault("previous-session");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new AccountSessionController(new WebsiteAccountGateway(new Transport(async (op, _, ct) =>
        {
            if (op == WebsiteOperation.Logout) return Reply(204, "");
            Assert.Equal(WebsiteOperation.AccountMe, op);
            started.SetResult();
            await release.Task.WaitAsync(ct);
            return Reply(200, Session);
        })), TimeProvider.System, vault);
        var pending = controller.RestoreSavedSessionAsync(CT);
        try
        {
            await started.Task.WaitAsync(CT);
            Assert.Equal(SessionAction.Completed, (await controller.LogoutAsync(CT)).Action);
        }
        finally { release.TrySetResult(); }
        Assert.Equal(SessionAction.Superseded, (await pending).Action);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Null(vault.Value);
        Assert.Equal(0, vault.Saves);
    }

    [Fact]
    public async Task FailedVaultSaveDoesNotPretendRememberedOrDowngradeLiveIdentity()
    {
        var vault = new Vault() { FailSave = true };
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.Login => Reply(200, Session),
            WebsiteOperation.ToolkitMe => Reply(200, """{"tester":true}"""),
            _ => throw new InvalidOperationException()
        }, vault: vault);
        await controller.LoginAsync("test@example.invalid", "fixture", CT);
        Assert.Equal(ProtocolFailure.SessionStorageUnavailable, (await controller.SaveCurrentSessionAsync(CT)).Failure);
        Assert.Null(vault.Value);
        Assert.True(controller.View.TesterAuthorized);
        Assert.Equal(SavedSessionState.NotSaved, controller.View.SavedSession);
    }

    [Fact]
    public async Task ForgetSavedSessionDoesNotSignOutLiveSession()
    {
        var vault = new Vault();
        var controller = Create((op, _) => op switch
        {
            WebsiteOperation.Login => Reply(200, Session),
            WebsiteOperation.ToolkitMe => Reply(200, """{"tester":true}"""),
            _ => throw new InvalidOperationException()
        }, vault: vault);
        await controller.LoginAsync("test@example.invalid", "fixture", CT);
        await controller.SaveCurrentSessionAsync(CT);
        Assert.Equal(SessionAction.Completed, (await controller.ForgetSavedSessionAsync(CT)).Action);
        Assert.Null(vault.Value);
        Assert.True(controller.View.TesterAuthorized);
    }

    [Fact]
    public async Task UnreadableSavedTokenNeverContactsWebsiteAndRequiresRemoval()
    {
        var vault = new Vault("fixture-token") { FailRead = true };
        var controller = Create((_, _) => throw new InvalidOperationException(), vault: vault);
        Assert.Equal(ProtocolFailure.SessionStorageUnavailable, (await controller.RestoreSavedSessionAsync(CT)).Failure);
        Assert.False(controller.View.TesterAuthorized);
        Assert.Equal(SavedSessionState.Unavailable, controller.View.SavedSession);
        Assert.Equal(ProtocolFailure.SessionStorageUnavailable, (await controller.RestoreSavedSessionAsync(CT)).Failure);
        Assert.Equal(1, vault.Reads);
        Assert.Equal(SessionAction.Completed, (await controller.ForgetSavedSessionAsync(CT)).Action);
        Assert.Null(vault.Value);
    }
}
