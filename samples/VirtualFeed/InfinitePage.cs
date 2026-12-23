using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NwUi.Contrib.Virtual;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>
/// A feed that loads 30 more posts as its end comes near, from a pretend server that can be told to fail: each load
/// retries a bounded number of times, then a Retry row shows; it stops at 600 posts.
/// </summary>
public sealed class InfinitePage : Component
{
    private const int Limit = 600;

    protected override Node Build()
    {
        var posts = new Signal<IReadOnlyList<string>>(Batch(0, 30));
        var latency = new Signal<string>("600");
        var failing = new Signal<bool>(false);
        var loads = new Signal<int>(0);

        VirtualList<string>? list = null;
        list = new VirtualList<string>
        {
            Items = () => posts.Value,
            Label = "Endless posts",
            DefaultSize = 90,
            Attributes = [Class("feed")],
            Row = new Slot<string>(text => Div(Class("card"), P(text))),
            OnNearEnd = async ct =>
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
            },
            HasMore = () => posts.Value.Count < Limit,
            NearEndThreshold = 600,
            Footer = new Slot(() => Div(
                Class("feed-footer"),
                Text(() => posts.Value.Count >= Limit
                    ? "That's everything."
                    : list!.NearEndLoader?.State is LoadState.Loading or LoadState.Waiting ? "Loading more…" : string.Empty))),
        };

        return Div(
            Class("page"),
            Div(
                Class("bar"),
                Label("Delay ", Select(Spread(Bind(latency)), Option("0"), Option("600"), Option("2000")), " ms"),
                Label(" ", Input(Type("checkbox"), Spread(Bind(failing))), " Server fails (3 attempts, then a Retry row)"),
                Button(Type("button"), OnClick(() => list!.ScrollToIndex(list.Count - 1, ScrollAlign.End)), "To the end")),
            El("output", Attr("id", "hud"), Text(() => $"{posts.Value.Count} of {Limit} posts · {loads.Value} load attempts · loader {list!.NearEndLoader?.State}")),
            Div(Class("row"), Style("height:70vh"), list));
    }

    private static List<string> Batch(int from, int count)
    {
        var batch = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var n = from + i;
            batch.Add($"Post {n}: " + new string('·', n * 37 % 240) + " end of post " + n + ".");
        }

        return batch;
    }
}
