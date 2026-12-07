namespace R4N.Launcher.Core.Operations;

/// <summary>A presentation deadline for a user-started maintenance task (Check files, Repair, Check all, Repair
/// damaged). Very quick successes stay on screen as "busy" until a deadline drawn uniformly between 2000 and 3000 ms
/// (inclusive) after the task was presented, so the producer can see that something was checked. It is a deadline,
/// never a sleep: the real work starts at once and is never slowed down, a task that takes longer finishes when it
/// finishes, and a failure or cancellation is shown immediately. Reopening a view that shows the same task reuses
/// its ticket, so the deadline is not restarted.</summary>
public sealed class MinimumDisplay(TimeProvider? clock = null, Func<int, int, int>? uniform = null)
{
    public const int MinMs = 2000, MaxMs = 3000;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    // inclusive bounds: Random.Next's upper bound is exclusive
    private readonly Func<int, int, int> _uniform = uniform ?? ((lo, hi) => Random.Shared.Next(lo, hi + 1));
    private readonly Dictionary<string, Ticket> _active = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public sealed class Ticket
    {
        internal Ticket(string key, long startedTimestamp, int floorMs) { Key = key; StartedTimestamp = startedTimestamp; FloorMs = floorMs; }
        public string Key { get; }
        public long StartedTimestamp { get; }
        /// <summary>The sampled minimum visible duration of this task, 2000-3000 ms.</summary>
        public int FloorMs { get; }
        internal int Generation;
    }

    /// <summary>Presents a task (or attaches to the one already presented under the same key).</summary>
    public Ticket Begin(string key)
    {
        lock (_lock)
        {
            if (_active.TryGetValue(key, out var t)) return t;
            t = new Ticket(key, _clock.GetTimestamp(), _uniform(MinMs, MaxMs));
            _active[key] = t;
            return t;
        }
    }

    public bool IsActive(string key) { lock (_lock) return _active.ContainsKey(key); }

    /// <summary>Remaining time until the ticket may show success (zero once the deadline passed).</summary>
    public TimeSpan Remaining(Ticket t)
    {
        var elapsed = _clock.GetElapsedTime(t.StartedTimestamp);
        var left = TimeSpan.FromMilliseconds(t.FloorMs) - elapsed;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>Called when the real work has finished: returns when the result may be presented. Success waits
    /// for the remaining part of the floor (an asynchronous timer on <see cref="TimeProvider"/>, no thread is
    /// blocked); failure and cancellation return at once. The ticket is released either way.</summary>
    public async Task CompleteAsync(Ticket t, bool success, CancellationToken ct = default)
    {
        try
        {
            if (success)
            {
                var left = Remaining(t);
                if (left > TimeSpan.Zero) await Task.Delay(left, _clock, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            lock (_lock) { if (_active.TryGetValue(t.Key, out var cur) && cur == t) _active.Remove(t.Key); }
        }
    }

    /// <summary>Runs <paramref name="work"/> at once and presents its result no earlier than the ticket's floor if
    /// it succeeded (as decided by <paramref name="succeeded"/>), immediately otherwise.</summary>
    public async Task<T> RunAsync<T>(string key, Func<Task<T>> work, Func<T, bool> succeeded, CancellationToken ct = default)
    {
        var ticket = Begin(key);
        T result;
        try { result = await work().ConfigureAwait(true); }
        catch
        {
            await CompleteAsync(ticket, false, CancellationToken.None).ConfigureAwait(true);
            throw;
        }
        await CompleteAsync(ticket, succeeded(result), ct).ConfigureAwait(true);
        return result;
    }
}
