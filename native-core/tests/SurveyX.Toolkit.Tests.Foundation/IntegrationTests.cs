using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Composition;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Presentation;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class CliContractTests
{
    [Theory]
    [InlineData(CliAction.Detect, "--detect=out.json")]
    [InlineData(CliAction.Install, "--install=excel-to-kml", "--feed=feed.json", "--result=out.json")]
    [InlineData(CliAction.Uninstall, "--uninstall=roadpro", "--feed=feed.json")]
    [InlineData(CliAction.AutoUpdate, "--auto-update", "--feed=feed.json", "--ask=slope,traverse")]
    [InlineData(CliAction.Startup, "--start-with-windows=off", "--result=out.json")]
    [InlineData(CliAction.AppCode, "--app-code=auto-draft", "--result=out.json")]
    public void LegacyCommandsParseWithoutExecution(CliAction action, params string[] args)
    {
        var result = LegacyCli.Parse(args);
        Assert.Equal(CliParseState.Valid, result.State);
        Assert.Equal(action, result.Invocation!.Action);
    }

    [Theory]
    [InlineData("--install=unknown", "--feed=feed.json")]
    [InlineData("--install=traverse")]
    [InlineData("--detect=a", "--detect=b")]
    [InlineData("--app-code=roadpro")]
    [InlineData("--start-with-windows=yes")]
    [InlineData("--auto-update", "--feed=feed.json", "--ask=unknown")]
    [InlineData("--detect=a", "--app-code=slope")]
    public void InvalidAndAmbiguousCommandsAreRejected(params string[] args) =>
        Assert.Equal(CliParseState.Invalid, LegacyCli.Parse(args).State);

    [Fact]
    public void LegacyExitCodesAndFieldsMatch()
    {
        var result = LegacyCli.PackageResult(false, true, "Blocked by Windows", null);
        Assert.Equal(3, result.ExitCode);
        using var document = JsonDocument.Parse(result.Json);
        Assert.False(document.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(document.RootElement.GetProperty("blocked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("version").ValueKind);
        Assert.Equal(0, LegacyCli.PackageResult(true, false, "OK", "1.2").ExitCode);
        Assert.Equal(1, LegacyCli.PackageResult(false, false, "Failed", null).ExitCode);
        Assert.Equal(1, LegacyCli.AppCodeResult(null).ExitCode);
        Assert.Equal("""{"code":null}""", LegacyCli.AppCodeResult(null).Json);
        Assert.Equal("""{"ok":true,"on":false}""", LegacyCli.StartupResult(true, false).Json);
        Assert.Equal(CliParseState.NotCommand, LegacyCli.Parse([]).State);
    }
}

public sealed class CompositionAndJobsTests
{
    [Fact]
    public async Task DependencyInjectionBuildsMockOnlyHomeAndSettings()
    {
        using var sink = new StringWriter();
        using var provider = PreviewComposition.Build(sink);
        var model = provider.GetRequiredService<HomeViewModel>();
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(6, model.Modules.Length);
        Assert.All(model.Modules, x => Assert.Equal(ModuleAvailability.Unknown, x.Availability));
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(AccountAccess.Unknown, (await provider.GetRequiredService<IAccountStatus>().GetStatusAsync(ct)).Access);
        Assert.Same(provider.GetRequiredService<ISettingsStore>(), provider.GetRequiredService<ISettingsStore>());
        Assert.NotSame(model, provider.GetRequiredService<HomeViewModel>());
    }

    private sealed class CaptureProgress : IProgress<JobProgress>
    {
        public List<JobProgress> Values { get; } = [];
        public void Report(JobProgress value) => Values.Add(value);
    }

    [Fact]
    public async Task CpuJobReturnsTypedValueAndProgress()
    {
        var scheduler = new BoundedJobScheduler(2, 4);
        var capture = new CaptureProgress();
        var result = await scheduler.RunAsync((_, progress) =>
        {
            progress.Report(new(JobStage.Processing, 50));
            progress.Report(new(JobStage.Finishing, 100));
            return 42;
        }, capture, TestContext.Current.CancellationToken);
        Assert.Equal(42, Assert.IsType<JobResult<int>.Completed>(result).Value);
        Assert.Equal(new[] { 50, 100 }, capture.Values.Select(p => p.Percent).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => new JobProgress(JobStage.Processing, 101));
    }

    [Fact]
    public async Task QueueIsBoundedAndWaitingCancellationReleasesAdmission()
    {
        var scheduler = new BoundedJobScheduler(1, 2);
        using var release = new ManualResetEventSlim();
        using var cancelWaiting = new CancellationTokenSource();
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ct = TestContext.Current.CancellationToken;
        var running = scheduler.RunAsync((token, _) =>
        {
            entered.SetResult(true);
            release.Wait(token);
            return 1;
        }, cancellationToken: ct);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            var waiting = scheduler.RunAsync((_, _) => 2, cancellationToken: cancelWaiting.Token);
            var full = await scheduler.RunAsync((_, _) => 3, cancellationToken: ct);
            Assert.IsType<JobResult<int>.QueueFull>(full);
            cancelWaiting.Cancel();
            Assert.IsType<JobResult<int>.Cancelled>(await waiting.WaitAsync(TimeSpan.FromSeconds(5), ct));
            var replacement = scheduler.RunAsync((_, _) => 4, cancellationToken: ct);
            release.Set();
            Assert.Equal(1, Assert.IsType<JobResult<int>.Completed>(await running).Value);
            Assert.Equal(4, Assert.IsType<JobResult<int>.Completed>(await replacement).Value);
        }
        finally
        {
            release.Set();
            await running;
        }
    }

    [Fact]
    public async Task CancellationOfRunningJobDoesNotPublishValue()
    {
        var scheduler = new BoundedJobScheduler(1, 1);
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = scheduler.RunAsync((token, _) =>
        {
            entered.SetResult(true);
            token.WaitHandle.WaitOne();
            token.ThrowIfCancellationRequested();
            return 1;
        }, cancellationToken: cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            cancellation.Cancel();
            Assert.IsType<JobResult<int>.Cancelled>(await running.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        }
        finally
        {
            cancellation.Cancel();
            await running;
        }
    }

    [Fact]
    public async Task JobErrorsAreRedactedAndCapacityRecovers()
    {
        var scheduler = new BoundedJobScheduler(1, 1);
        var ct = TestContext.Current.CancellationToken;
        var failed = await scheduler.RunAsync<int>((_, _) => throw new IOException("private path"), cancellationToken: ct);
        Assert.IsType<JobResult<int>.Failed>(failed);
        Assert.DoesNotContain("private path", failed.ToString());
        var completed = await scheduler.RunAsync((_, _) => 1, cancellationToken: ct);
        Assert.IsType<JobResult<int>.Completed>(completed);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.IsType<JobResult<int>.Cancelled>(await scheduler.RunAsync((_, _) => 1, cancellationToken: cancelled.Token));
    }
}
