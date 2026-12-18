namespace SurveyX.Toolkit.Application;

public enum JobState { Completed, Cancelled, QueueFull, Failed }
public enum JobStage { Preparing, Processing, Validating, Finishing }

public readonly record struct JobProgress
{
    public JobStage Stage { get; }
    public int Percent { get; }

    public JobProgress(JobStage stage, int percent)
    {
        if (!Enum.IsDefined(stage)) throw new ArgumentOutOfRangeException(nameof(stage));
        if (percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        Stage = stage;
        Percent = percent;
    }
}

public abstract record JobResult<T>(JobState State)
{
    public sealed record Completed(T Value) : JobResult<T>(JobState.Completed);
    public sealed record Cancelled() : JobResult<T>(JobState.Cancelled);
    public sealed record QueueFull() : JobResult<T>(JobState.QueueFull);
    public sealed record Failed() : JobResult<T>(JobState.Failed);
}

/// <summary>Process-local admission and worker limits for synchronous CPU-bound pure jobs.
/// Cancellation is cooperative. No file operations, persistence, process launch, or network.
/// Progress consumers must marshal to their UI thread (e.g. System.Progress&lt;T&gt;).</summary>
public sealed class BoundedJobScheduler
{
    private readonly SemaphoreSlim _admission;
    private readonly SemaphoreSlim _workers;
    private static readonly IProgress<JobProgress> NoProgress = new NullProgress();

    public BoundedJobScheduler(int maxWorkers, int maxOutstanding)
    {
        if (maxWorkers is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(maxWorkers));
        if (maxOutstanding < maxWorkers || maxOutstanding > 64)
            throw new ArgumentOutOfRangeException(nameof(maxOutstanding));
        _workers = new(maxWorkers, maxWorkers);
        _admission = new(maxOutstanding, maxOutstanding);
    }

    public async Task<JobResult<T>> RunAsync<T>(
        Func<CancellationToken, IProgress<JobProgress>, T> operation,
        IProgress<JobProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (cancellationToken.IsCancellationRequested) return new JobResult<T>.Cancelled();
        if (!_admission.Wait(0)) return new JobResult<T>.QueueFull();
        bool acquiredWorker = false;
        try
        {
            await _workers.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquiredWorker = true;
            var value = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return operation(cancellationToken, progress ?? NoProgress);
            }, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new JobResult<T>.Completed(value);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new JobResult<T>.Cancelled();
        }
        catch (Exception)
        {
            // No exception text, stack trace, coordinates or raw input enters the job result.
            return new JobResult<T>.Failed();
        }
        finally
        {
            if (acquiredWorker) _workers.Release();
            _admission.Release();
        }
    }

    private sealed class NullProgress : IProgress<JobProgress>
    {
        public void Report(JobProgress value) { }
    }
}
