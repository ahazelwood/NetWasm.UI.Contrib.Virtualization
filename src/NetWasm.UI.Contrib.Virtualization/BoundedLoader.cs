using System;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Reactive;

namespace NetWasm.UI.Contrib;

/// <summary>What a <see cref="BoundedLoader"/> is doing.</summary>
public enum LoadState
{
    /// <summary>Nothing runs; the last load, if any, succeeded.</summary>
    Idle = 0,

    /// <summary>A load runs.</summary>
    Loading = 1,

    /// <summary>A load failed and another attempt is due after a delay.</summary>
    Waiting = 2,

    /// <summary>Every attempt failed. Nothing runs again until <see cref="BoundedLoader.Retry"/>.</summary>
    Failed = 3,
}

/// <summary>
/// Runs a load and, when it fails, tries again after a growing delay, at most <see cref="MaxAttempts"/> times in all.
/// Then it stops in <see cref="LoadState.Failed"/> until <see cref="Retry"/>: a page that keeps failing never loops.
/// The delays use <c>Html.After</c>, so <c>TestRenderer.AdvanceTime</c> drives them in tests.
/// </summary>
public sealed class BoundedLoader : IDisposable
{
    private readonly Func<CancellationToken, Task> load;
    private readonly Action? succeeded;
    private readonly Action? failed;
    private readonly Signal<LoadState> state = new(LoadState.Idle);
    private CancellationTokenSource? cts;
    private IDisposable? timer;
    private int attempt;
    private int run;
    private bool disposed;

    /// <param name="load">The load. Its task failing (or being cancelled) counts as a failed attempt.</param>
    /// <param name="succeeded">Called after a load succeeds.</param>
    /// <param name="maxAttempts">The most attempts in a row, the first included.</param>
    /// <param name="firstDelayMs">The delay before the first retry; each later one doubles it.</param>
    /// <param name="failed">Called when the last attempt has failed.</param>
    public BoundedLoader(Func<CancellationToken, Task> load, Action? succeeded = null, int maxAttempts = 3, int firstDelayMs = 500, Action? failed = null)
    {
        this.load = load ?? throw new ArgumentNullException(nameof(load));
        this.succeeded = succeeded;
        this.failed = failed;
        MaxAttempts = Math.Max(1, maxAttempts);
        FirstDelayMs = Math.Max(0, firstDelayMs);
    }

    /// <summary>The most attempts one <see cref="Start"/> or <see cref="Retry"/> makes, the first included.</summary>
    public int MaxAttempts { get; }

    /// <summary>The delay before the second attempt; each later one waits twice as long as the one before.</summary>
    public int FirstDelayMs { get; }

    /// <summary>The state (a tracked read).</summary>
    public LoadState State => state.Value;

    /// <summary>The attempts made since the last <see cref="Start"/> or <see cref="Retry"/>.</summary>
    public int Attempts => attempt;

    /// <summary>The error of the last failed attempt, or null.</summary>
    public Exception? Error { get; private set; }

    /// <summary>True while a load runs or waits to run again.</summary>
    public bool IsBusy => state.Peek() is LoadState.Loading or LoadState.Waiting;

    /// <summary>Starts a load unless one is running, waiting or has failed for good.</summary>
    public void Start()
    {
        if (disposed || state.Peek() != LoadState.Idle)
        {
            return;
        }

        attempt = 0;
        Run();
    }

    /// <summary>After <see cref="LoadState.Failed"/>: starts over with a fresh set of attempts.</summary>
    public void Retry()
    {
        if (disposed || state.Peek() != LoadState.Failed)
        {
            return;
        }

        attempt = 0;
        Run();
    }

    /// <summary>The delay before attempt <paramref name="next"/> (2 for the first retry).</summary>
    public int DelayBefore(int next) => next <= 1 ? 0 : (int)Math.Min(int.MaxValue, (long)FirstDelayMs << Math.Min(next - 2, 16));

    private void Run()
    {
        timer = null;
        attempt++;
        var id = ++run;
        cts?.Dispose();
        cts = new CancellationTokenSource();
        state.Value = LoadState.Loading;
        Task task;
        try
        {
            task = load(cts.Token) ?? Task.CompletedTask;
        }
        catch (Exception ex)
        {
            task = Task.FromException(ex);
        }

        if (task.IsCompleted)
        {
            Complete(id, task);
        }
        else
        {
            _ = Await(id, task);
        }
    }

    private async Task Await(int id, Task task)
    {
        try
        {
            await task;
        }
        catch (Exception)
        {
            // Read below through the task itself.
        }

        // Checked here too, so a load that ended after its loader went doesn't start a batch at all.
        if (!disposed && id == run)
        {
            Scheduler.Batch(() => Complete(id, task));
        }
    }

    private void Complete(int id, Task task)
    {
        // A load that was disposed meanwhile, or replaced by a later run, has nothing more to say.
        if (disposed || id != run)
        {
            return;
        }

        if (task.Status == TaskStatus.RanToCompletion)
        {
            Error = null;
            state.Value = LoadState.Idle;
            succeeded?.Invoke();
            return;
        }

        Error = task.Exception?.GetBaseException() ?? new OperationCanceledException();
        if (attempt >= MaxAttempts)
        {
            state.Value = LoadState.Failed;
            failed?.Invoke();
            return;
        }

        state.Value = LoadState.Waiting;
        timer = Html.After(DelayBefore(attempt + 1), Run);
    }

    public void Dispose()
    {
        disposed = true;
        timer?.Dispose();
        timer = null;
        cts?.Cancel();
        cts?.Dispose();
        cts = null;
    }
}
