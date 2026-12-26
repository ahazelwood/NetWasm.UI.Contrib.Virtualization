using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>
/// A feed that loads 30 more posts as its end comes near, from a pretend server that can be told to fail: each load
/// retries a bounded number of times, then a Retry row shows; it stops at 600 posts.
/// </summary>
public sealed partial class InfinitePage : IDemo
{
    private const int Limit = 600;

    private readonly Signal<IReadOnlyList<string>> posts = new(Batch(0, 30));
    private readonly Signal<string> latency = new("600");
    private readonly Signal<bool> failing = new(false);
    private readonly Signal<int> loads = new(0);

    // The list exists once the page is built: what is read from it waits for that.
    private readonly Signal<bool> ready = new(false);

    public int Total => posts.Value.Count;

    partial void OnInit() => OnMount(() => ready.Value = true);

    private LoadState? Loader => ready.Value ? list.NearEndLoader?.State : null;

    private async Task LoadMore(CancellationToken ct)
    {
        loads.Value++;
        await Demo.Delay(Demo.Number(latency.Peek(), 600), ct);
        if (failing.Peek())
        {
            throw new InvalidOperationException("The server is down.");
        }

        var current = posts.Peek();
        var next = new List<string>(current);
        next.AddRange(Batch(current.Count, Math.Min(30, Limit - current.Count)));
        posts.Value = next;
    }

    private string FooterText() =>
        posts.Value.Count >= Limit ? "That's everything."
        : Loader is LoadState.Loading or LoadState.Waiting ? "Loading more…"
        : string.Empty;

    private string Hud() => $"{Demo.Count(posts.Value.Count)} of {Demo.Count(Limit)} posts · {Demo.Count(loads.Value)} load attempts · loader {Loader}";

    private static List<string> Batch(int from, int count)
    {
        var batch = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var n = from + i;
            batch.Add($"Post {n}. " + Demo.Prose(new Random(n), 4 + n * 37 % 60));
        }

        return batch;
    }
}
