using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Monotonic, throttled durable progress for a running local job. Call Report from
/// the worker, not the UI thread. Completion is a separate mandatory terminal transaction.</summary>
public sealed class DurableJobCheckpoint
{
    private readonly LocalToolkitDatabase _database;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private DurableJob _saved;
    private long _lastWriteTimestamp;
    private int _latest;
    private bool _failed;

    public DurableJobCheckpoint(LocalToolkitDatabase database, DurableJob started, TimeProvider? clock = null)
    {
        if (started.State != DurableJobState.Running) throw new ArgumentException("Running job required.", nameof(started));
        _database = database;
        _saved = started;
        _latest = started.Progress;
        _clock = clock ?? TimeProvider.System;
        _lastWriteTimestamp = _clock.GetTimestamp();
    }

    public LocalResult<DurableJob> Report(int percent)
    {
        lock (_gate)
        {
            if (percent is < 0 or > 100 || _saved.State != DurableJobState.Running)
                return new LocalResult<DurableJob>.Failure(LocalFailure.InvalidInput);
            if (_failed) return new LocalResult<DurableJob>.Failure(LocalFailure.Unavailable);
            _latest = Math.Max(_latest, Math.Min(99, percent));
            if (_latest - _saved.Progress < 5 || _clock.GetElapsedTime(_lastWriteTimestamp) < TimeSpan.FromSeconds(1))
                return new LocalResult<DurableJob>.Success(_saved);
            var result = _database.UpdateJob(_saved.Id, _saved.Revision, DurableJobState.Running, _latest);
            if (result is LocalResult<DurableJob>.Success ok)
            {
                _saved = ok.Value;
                _lastWriteTimestamp = _clock.GetTimestamp();
            }
            else _failed = true;
            return result;
        }
    }

    public LocalResult<DurableJob> Finish(DurableJobState state)
    {
        lock (_gate)
        {
            if (state is not (DurableJobState.Completed or DurableJobState.Cancelled or DurableJobState.Failed) ||
                _saved.State != DurableJobState.Running)
                return new LocalResult<DurableJob>.Failure(LocalFailure.InvalidInput);
            // Never publish a successful result after a failed intermediate checkpoint.
            if (_failed) state = DurableJobState.Failed;
            var result = _database.UpdateJob(_saved.Id, _saved.Revision, state,
                state == DurableJobState.Completed ? 100 : _latest);
            if (result is LocalResult<DurableJob>.Success ok) _saved = ok.Value;
            return result;
        }
    }
}
