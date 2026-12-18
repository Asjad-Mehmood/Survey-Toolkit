using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using SurveyX.Engine.Core;
using SurveyX.Toolkit.Application;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _sampleCancellation;
    private TextBlock? _jobSummary;
    private ProgressBar? _jobProgress;
    private Button? _jobStart;
    private Button? _jobCancel;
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
        UpdateJobControls();
        return Page(Section(Heading("Jobs"), Secondary("Background processing · up to two workers, eight admitted jobs")),
            Card(Section(Text("Synthetic distance calculation", 18, true),
                Secondary("100,000 fixed 3-4-5 triangles. No survey files are used. Timing is a single preview run, not a benchmark."),
                _jobSummary, _jobProgress, _jobStart, _jobCancel)));
    }

    private void DetachJobControls()
    {
        _jobSummary = null;
        _jobProgress = null;
        _jobStart = null;
        _jobCancel = null;
    }

    private void UpdateJobControls()
    {
        if (_closed) return;
        if (_jobSummary is not null) _jobSummary.Text = _jobStatus;
        if (_jobProgress is not null) _jobProgress.Value = _progress;
        if (_jobStart is not null) _jobStart.IsEnabled = _sampleCancellation is null;
        if (_jobCancel is not null) _jobCancel.IsEnabled = _sampleCancellation is not null;
    }

    private async Task RunSampleAsync()
    {
        if (_closed || _sampleCancellation is not null) return;
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _sampleCancellation = source;
        _progress = 0;
        _jobStatus = "Calculating synthetic grid distances…";
        UpdateJobControls();
        var progress = new DispatchProgress(value => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && ReferenceEquals(_sampleCancellation, source))
            {
                _progress = Math.Max(_progress, value.Percent);
                UpdateJobControls();
            }
        }));
        try
        {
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
            if (!_closed) _jobStatus = "Calculation could not be completed.";
        }
        finally
        {
            _sampleCancellation = null;
            source.Dispose();
            UpdateJobControls();
        }
    }
}
