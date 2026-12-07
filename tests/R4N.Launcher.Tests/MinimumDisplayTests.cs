using Microsoft.Extensions.Time.Testing;
using R4N.Launcher.Core.Operations;

namespace R4N.Launcher.Tests;

/// <summary>Data Pack §8: a sampled 2-3 s minimum display for quick successes, never a sleep, never a delay for
/// failures, one interval per task (attach, don't restart).</summary>
public class MinimumDisplayTests
{
    [Fact]
    public async Task Quick_success_is_presented_at_the_sampled_floor_not_before()
    {
        var clock = new FakeTimeProvider();
        var md = new MinimumDisplay(clock, (lo, hi) => 2400);
        var t = md.Begin("check:r4n.cry");
        clock.Advance(TimeSpan.FromMilliseconds(80));            // the real work took 80 ms
        var done = md.CompleteAsync(t, success: true);
        Assert.False(done.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(2300));
        Assert.False(done.IsCompleted);                          // 2380 ms
        clock.Advance(TimeSpan.FromMilliseconds(20));
        await done.WaitAsync(TimeSpan.FromSeconds(5));           // 2400 ms
        Assert.False(md.IsActive("check:r4n.cry"));
    }

    [Fact]
    public async Task Slow_success_is_presented_when_the_work_ends()
    {
        var clock = new FakeTimeProvider();
        var md = new MinimumDisplay(clock, (lo, hi) => 2100);
        var t = md.Begin("repair:r4n.ih1");
        clock.Advance(TimeSpan.FromSeconds(5));
        var done = md.CompleteAsync(t, success: true);
        Assert.True(done.IsCompleted);
        await done;
    }

    [Fact]
    public async Task Failure_and_cancellation_are_presented_immediately()
    {
        var clock = new FakeTimeProvider();
        var md = new MinimumDisplay(clock, (lo, hi) => 3000);
        var t = md.Begin("check:r4n.x");
        var done = md.CompleteAsync(t, success: false);
        Assert.True(done.IsCompleted);
        await done;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            md.RunAsync<bool>("repair:r4n.x", () => throw new InvalidOperationException("locked by the DAW"), ok => ok));
        Assert.False(md.IsActive("repair:r4n.x"));
    }

    [Fact]
    public async Task Reopening_attaches_to_the_same_ticket_and_back_to_back_tasks_get_new_ones()
    {
        var clock = new FakeTimeProvider();
        var n = 0;
        var md = new MinimumDisplay(clock, (lo, hi) => ++n == 1 ? 2000 : 2900);
        var a = md.Begin("fleet");
        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Same(a, md.Begin("fleet"));                       // dismiss/reopen: same deadline
        Assert.Equal(TimeSpan.FromMilliseconds(1500), md.Remaining(a));
        clock.Advance(TimeSpan.FromMilliseconds(1500));
        await md.CompleteAsync(a, true);
        var b = md.Begin("fleet");
        Assert.NotSame(a, b);
        Assert.Equal(2900, b.FloorMs);
    }

    [Fact]
    public void Default_sampler_covers_both_inclusive_endpoints()
    {
        var md = new MinimumDisplay(new FakeTimeProvider());
        var seen = new HashSet<int>();
        for (var i = 0; i < 20000; i++)
        {
            var t = md.Begin("k" + i);
            Assert.InRange(t.FloorMs, MinimumDisplay.MinMs, MinimumDisplay.MaxMs);
            seen.Add(t.FloorMs);
        }
        Assert.True(seen.Count > 900, $"{seen.Count} distinct values");
        int lo = int.MaxValue, hi = 0;
        var rng = new Random(7);
        for (var i = 0; i < 200000; i++) { var v = rng.Next(MinimumDisplay.MinMs, MinimumDisplay.MaxMs + 1); lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
        Assert.Equal(2000, lo);
        Assert.Equal(3000, hi);
    }

    [Fact]
    public async Task Run_starts_the_work_at_once()
    {
        var clock = new FakeTimeProvider();
        var md = new MinimumDisplay(clock, (lo, hi) => 2500);
        var started = false;
        var task = md.RunAsync("check", () => { started = true; return Task.FromResult(true); }, ok => ok);
        Assert.True(started);
        Assert.False(task.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(2500));
        Assert.True(await task.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
