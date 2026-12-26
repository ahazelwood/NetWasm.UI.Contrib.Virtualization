using NetWasm.UI;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

public class BoundedLoaderTests
{
    // Html.After needs a live renderer and its fake clock.
    private sealed class Host : Component
    {
        protected override Node Build() => Div();
    }

    [Fact]
    public void A_failing_load_is_tried_at_most_MaxAttempts_times_with_doubling_delays()
    {
        using var r = TestRenderer.Render(new Host());
        var calls = 0;
        var failures = 0;
        using var loader = new BoundedLoader(
            _ => { calls++; return Task.FromException(new InvalidOperationException("offline")); },
            maxAttempts: 3,
            firstDelayMs: 500,
            failed: () => failures++);

        loader.Start();
        Assert.Equal(1, calls);
        Assert.Equal(LoadState.Waiting, loader.State);
        Assert.True(loader.IsBusy);

        r.AdvanceTime(499);
        Assert.Equal(1, calls);
        r.AdvanceTime(1);
        Assert.Equal(2, calls);

        // The next delay is twice the first.
        r.AdvanceTime(999);
        Assert.Equal(2, calls);
        r.AdvanceTime(1);
        Assert.Equal(3, calls);

        Assert.Equal(LoadState.Failed, loader.State);
        Assert.Equal(1, failures);
        Assert.Equal("offline", loader.Error?.Message);
        Assert.False(loader.IsBusy);

        // Nothing runs again by itself, and Start doesn't restart a failed load either.
        r.AdvanceTime(60_000);
        loader.Start();
        Assert.Equal(3, calls);

        loader.Retry();
        Assert.Equal(4, calls);
        Assert.Equal(1, loader.Attempts);
    }

    [Fact]
    public void A_load_that_succeeds_on_a_retry_reports_once_and_goes_idle()
    {
        using var r = TestRenderer.Render(new Host());
        var calls = 0;
        var successes = 0;
        using var loader = new BoundedLoader(
            _ => ++calls < 2 ? throw new IOException("flaky") : Task.CompletedTask,
            () => successes++,
            firstDelayMs: 100);

        loader.Start();
        r.AdvanceTime(100);

        Assert.Equal(2, calls);
        Assert.Equal(1, successes);
        Assert.Equal(LoadState.Idle, loader.State);
        Assert.Null(loader.Error);

        // Retry only follows a failure.
        loader.Retry();
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Start_while_a_load_runs_does_nothing_and_a_late_result_after_dispose_is_ignored()
    {
        using var inline = new Late();
        using var r = TestRenderer.Render(new Host());
        var pending = new TaskCompletionSource();
        var calls = 0;
        var successes = 0;
        CancellationToken token = default;
        var loader = new BoundedLoader(ct => { calls++; token = ct; return pending.Task; }, () => successes++);

        loader.Start();
        loader.Start();
        Assert.Equal(1, calls);
        Assert.Equal(LoadState.Loading, loader.State);

        loader.Dispose();
        Assert.True(token.IsCancellationRequested);
        pending.SetResult();

        Assert.Equal(0, successes);
        loader.Start();
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Delays_double_and_stay_bounded()
    {
        using var loader = new BoundedLoader(_ => Task.CompletedTask, maxAttempts: 0, firstDelayMs: -5);

        Assert.Equal(1, loader.MaxAttempts);
        Assert.Equal(0, loader.FirstDelayMs);

        using var other = new BoundedLoader(_ => Task.CompletedTask, firstDelayMs: 250);
        Assert.Equal(0, other.DelayBefore(1));
        Assert.Equal(250, other.DelayBefore(2));
        Assert.Equal(500, other.DelayBefore(3));
        Assert.Equal(250 << 16, other.DelayBefore(100));

        // Doubled past what an int holds: the longest wait there is, not a negative one.
        using var slow = new BoundedLoader(_ => Task.CompletedTask, firstDelayMs: 60_000);
        Assert.Equal(int.MaxValue, slow.DelayBefore(100));
        Assert.Throws<ArgumentNullException>(() => new BoundedLoader(null!));
    }
}
