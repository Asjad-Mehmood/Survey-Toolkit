using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using SurveyX.Engine.Core;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _sampleCancellation;
    private TextBlock? _jobSummary;
    private ProgressBar? _jobProgress;
    private Button? _jobStart;
    private Button? _jobCancel;
    private TextBlock? _jobHistory;
    private bool _refreshingJobHistory, _jobFinalizing;
    private int _progress;
    private string _jobStatus = "No calculation has been run.";
    private sealed record SampleResult(int Segments, double TotalMetres, double ElapsedMs);
    private sealed class DispatchProgress(Action<JobProgress> report) : IProgress<JobProgress>
    {
        public void Report(JobProgress value) => report(value);
    }

    private UIElement JobsPage()
    {
        _jobSummary = Text(_jobStatus);
        AutomationProperties.SetLiveSetting(_jobSummary, AutomationLiveSetting.Polite);
        _jobProgress = new ProgressBar { Minimum = 0, Maximum = 100, Value = _progress };
        AutomationProperties.SetName(_jobProgress, "Calculation progress");
        _jobStart = Action("Run synthetic calculation", () => _ = RunSampleAsync(), true);
        _jobCancel = Action("Cancel calculation", () => _sampleCancellation?.Cancel());
        _jobHistory = Secondary("Opening recent local job history…");
        AutomationProperties.SetLiveSetting(_jobHistory, AutomationLiveSetting.Polite);
        UpdateJobControls();
        _ = RefreshJobHistoryAsync();
        return Page(PageHeader("Activity", "Background processing · up to two workers, eight admitted jobs"),
            Card(Section(Text("Synthetic distance calculation", 18, true),
                Secondary("100,000 fixed 3-4-5 triangles. No survey files are used. Timing is a single preview run, not a benchmark."),
                _jobSummary, _jobProgress, ResponsiveCards([_jobStart, _jobCancel], 2, 240))),
            Card(Section(Text("Recent job history", 18, true),
                Secondary("Status records survive restart. Interrupted jobs are never automatically rerun. Results and survey files are not stored here."),
                _jobHistory, Action("Refresh history", () => _ = RefreshJobHistoryAsync()))));
    }

    private void DetachJobControls()
    {
        _jobSummary = null;
        _jobProgress = null;
        _jobStart = null;
        _jobCancel = null;
        _jobHistory = null;
    }

    private void UpdateJobControls()
    {
        if (_closed) return;
        if (_jobSummary is not null) _jobSummary.Text = _jobStatus;
        if (_jobProgress is not null) _jobProgress.Value = _progress;
        if (_jobStart is not null) _jobStart.IsEnabled = _sampleCancellation is null && _localDatabase is not null && !_localBusy && !_restoreScheduled;
        if (_jobCancel is not null) _jobCancel.IsEnabled = _sampleCancellation is not null && !_jobFinalizing;
    }

    private async Task RefreshJobHistoryAsync()
    {
        if (_closed || _jobHistory is null || _refreshingJobHistory) return;
        if (_localDatabase is not { } db)
        {
            _jobHistory.Text = _localBusy ? "Opening local storage…" : "Local job history unavailable.";
            return;
        }
        _refreshingJobHistory = true;
        try
        {
            var history = await Task.Run(() => db.ReadRecentJobs(20));
            if (_closed || _jobHistory is null) return;
            _jobHistory.Text = history is LocalResult<System.Collections.Immutable.ImmutableArray<DurableJob>>.Success ok
                ? (ok.Value.IsEmpty ? "No recorded jobs." : string.Join("\n", ok.Value.Select(job =>
                    $"{job.Kind} · {job.State} · {job.Progress}% · {DateTimeOffset.FromUnixTimeMilliseconds(job.UpdatedUnixMs).ToLocalTime():g}")))
                : "Job history unavailable (" + FailureCode(history) + ").";
        }
        catch (Exception) { if (!_closed && _jobHistory is not null) _jobHistory.Text = "Job history unavailable."; }
        finally { _refreshingJobHistory = false; }
    }

    private async Task RunSampleAsync()
    {
        if (_closed || _sampleCancellation is not null || _localBusy || _restoreScheduled) return;
        if (_localDatabase is not { } db)
        {
            _jobStatus = "Persistent job storage must be ready before starting.";
            UpdateJobControls();
            return;
        }
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _sampleCancellation = source;
        _progress = 0;
        _jobStatus = "Calculating synthetic grid distances…";
        UpdateJobControls();
        RefreshLocalControls();
        DurableJobCheckpoint? checkpoint = null;
        var progress = new DispatchProgress(value =>
        {
            // The scheduler calls progress on its worker; durable writes are throttled there.
            if (checkpoint?.Report(value.Percent) is LocalResult<DurableJob>.Failure)
                throw new IOException("Durable progress checkpoint failed.");
            DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && ReferenceEquals(_sampleCancellation, source))
            {
                _progress = Math.Max(_progress, value.Percent);
                UpdateJobControls();
            }
            });
        });
        DurableJob? durable = null;
        try
        {
            var created = await Task.Run(() => db.CreateJob(Guid.NewGuid(), DurableJobKind.Calculation));
            if (created is not LocalResult<DurableJob>.Success queued)
            {
                if (!_closed) _jobStatus = "Job not started: local history could not be written.";
                return;
            }
            durable = queued.Value;
            if (_closed || source.IsCancellationRequested)
            {
                await Task.Run(() => db.UpdateJob(queued.Value.Id, queued.Value.Revision, DurableJobState.Cancelled, 0));
                if (!_closed) _jobStatus = "Calculation cancelled before starting.";
                return;
            }
            var started = await Task.Run(() => db.UpdateJob(queued.Value.Id, queued.Value.Revision, DurableJobState.Running, 0));
            if (started is not LocalResult<DurableJob>.Success running)
            {
                await Task.Run(() => db.UpdateJob(queued.Value.Id, queued.Value.Revision, DurableJobState.Cancelled, 0));
                if (!_closed) _jobStatus = "Job not started: local checkpoint could not be written.";
                return;
            }
            durable = running.Value;
            checkpoint = new DurableJobCheckpoint(db, running.Value);
            if (_closed) return; // Next launch will recover this record.
            var scheduler = _services.GetRequiredService<BoundedJobScheduler>();
            var result = await scheduler.RunAsync((token, report) =>
            {
                var watch = Stopwatch.StartNew();
                const int count = 100_000;
                double total = 0;
                for (int i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var a = new ProjectedPoint(400000 + (i % 1000) * 10, 3700000 + (i / 1000) * 10, 32643);
                    var b = new ProjectedPoint(a.EastingMetres + 3, a.NorthingMetres + 4, 32643);
                    var distance = PlanarGeometry.Distance(a, b, token);
                    if (distance is not EngineResult<Length>.Success success) throw new InvalidOperationException();
                    total += success.Value.Metres;
                    if ((i + 1) % 5000 == 0) report.Report(new(JobStage.Processing, (i + 1) * 100 / count));
                }
                return new SampleResult(count, total, watch.Elapsed.TotalMilliseconds);
            }, progress, source.Token);
            if (_closed) return;
            _jobFinalizing = true;
            _jobStatus = "Saving final job checkpoint…";
            UpdateJobControls();
            var finalState = result.State switch
            {
                JobState.Completed => DurableJobState.Completed,
                JobState.Cancelled => DurableJobState.Cancelled,
                _ => DurableJobState.Failed
            };
            var recorded = await Task.Run(() => checkpoint.Finish(finalState));
            if (_closed) return;
            if (recorded is not LocalResult<DurableJob>.Success saved || saved.Value.State != finalState)
            {
                _jobStatus = "Calculation ended, but its final checkpoint could not be saved. No result published.";
                return;
            }
            durable = null;
            if (result is JobResult<SampleResult>.Completed completed)
            {
                _progress = 100;
                _jobStatus = $"{completed.Value.Segments:N0} segments · {completed.Value.TotalMetres:N3} m · {completed.Value.ElapsedMs:N1} ms";
            }
            else
                _jobStatus = result.State switch
                {
                    JobState.Cancelled => "Calculation cancelled. No partial result published.",
                    JobState.QueueFull => "Job queue full. Try again later.",
                    _ => "Calculation could not be completed."
                };
        }
        catch (Exception)
        {
            if (!_closed && durable is { State: DurableJobState.Running } failed)
                await Task.Run(() => checkpoint is not null ? checkpoint.Finish(DurableJobState.Failed) : db.UpdateJob(failed.Id, failed.Revision, DurableJobState.Failed, 0));
            if (!_closed) _jobStatus = "Calculation could not be completed.";
        }
        finally
        {
            _sampleCancellation = null;
            _jobFinalizing = false;
            source.Dispose();
            UpdateJobControls();
            if (!_closed) { RefreshLocalControls(); await RefreshJobHistoryAsync(); }
        }
    }
}
