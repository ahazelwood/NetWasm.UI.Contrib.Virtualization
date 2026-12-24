using System;
using System.Collections.Generic;
using System.Globalization;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>A post: text only, text with an image, or long text.</summary>
public sealed record Post(int Id, string Author, string Title, string Body, int ImageHeight);

/// <summary>
/// 10,000 posts of three kinds in a <see cref="VirtualList{T}"/>, with controls to add and remove batches of posts at
/// the top, at the end or in the middle, jump to a post, expand and collapse posts in place, pick what stays still, and
/// resize or move the list. Images arrive a moment after their card renders, so cards above the view grow while the
/// user reads.
/// </summary>
public sealed partial class FeedPage
{
    private static readonly string[] Authors = ["Ada", "Grace", "Linus", "Barbara", "Ken", "Margaret", "Alan", "Frances"];

    private static readonly string[] Words =
        "the a list of items renders only what is in view while each row is measured and its size kept so scrolling stays smooth and nothing jumps when images load above the reader"
            .Split(' ');

    // The feed as the user left it, one per mode: switching tabs and back brings it back (GetState, InitialState).
    private static readonly Saved?[] saved = new Saved?[2];

    // Where the sticky controls stick: below the fixed bar (2.9rem, index.html's --bar) and a gap of 0.25rem, at 16px.
    private const double ControlsTop = (2.9 + 0.25) * 16;

    private readonly Signal<IReadOnlyList<Post>> posts = new([]);
    private readonly Signal<bool> seekOn = new(false);
    private readonly Signal<string> batch = new("25");
    private readonly Signal<string> at = new("100");
    private readonly Signal<string> jump = new("5000");
    private readonly Signal<string> align = new("Start");
    private readonly Signal<string> hold = new("None");
    private readonly Signal<string> width = new("42rem");
    private readonly Signal<string> height = new("70vh");
    private readonly Signal<bool> shifted = new(false);
    private readonly Signal<ItemRange> range = new(ItemRange.Empty);
    private readonly Signal<string> edges = new("at start");
    private readonly Signal<string> status = new(string.Empty);
    private readonly Signal<bool> ready = new(false);

    // Expanded posts, by id: a card scrolled away and back is built again and must open as it was. The set holds the
    // state; the signal only says when to read it again.
    private readonly Signal<int> flips = new(0);
    private HashSet<int> expanded = new();
    private Random random = new(20261220);
    private int nextId;
    private Saved? back;

    private sealed record Saved(IReadOnlyList<Post> Posts, VirtualListState State, HashSet<int> Expanded, Random Random, int NextId, string Hold);

    /// <summary>Scroll with the page (<see cref="VirtualList{T}.ScrollsWithPage"/>) instead of in a box.</summary>
    public bool Page { get; set; }

    partial void OnInit()
    {
        var mode = Page ? 1 : 0;
        back = saved[mode];
        if (back is not null)
        {
            expanded = back.Expanded;
            random = back.Random;
            nextId = back.NextId;
            hold.Value = back.Hold;
        }

        posts.Value = back?.Posts ?? Generate(10_000);

        // Light placeholders while the feed is flung fast: on and off at any time.
        var seekSlot = new Slot<int>(i => Div(Class("seek"), Span(Class("seek-line")), Span(Class("seek-line short"))));
        _ = new Effect(() =>
        {
            var on = seekOn.Value;
            if (list is not null)
            {
                list.ScrollSeekPlaceholder = on ? seekSlot : null;
            }
        });

        OnMount(() =>
        {
            ready.Value = true;
            if (Page)
            {
                // In the page, the fixed bar and the sticky controls cover the top of the window: a jump lands below them.
                OnResize(controls, rect => list.ScrollPaddingStart = rect.Height + ControlsTop);
            }
        });
        OnCleanup(() => saved[mode] = new Saved(posts.Peek(), list.GetState(), expanded, random, nextId, hold.Peek()));
    }

    private static double Estimate(Post post) => post.ImageHeight > 0 ? 180 + post.ImageHeight : post.Body.Length > 400 ? 220 : 140;

    // AnchorMode holds a view that is at the edge; going there first is up to the app.
    private void HoldAt(VirtualAnchorMode mode)
    {
        list.AnchorMode = mode;
        if (mode == VirtualAnchorMode.End && list.Count > 0)
        {
            list.ScrollToIndex(list.Count - 1, ScrollAlign.End);
        }
        else if (mode == VirtualAnchorMode.Start && list.Count > 0 && !list.IsAtStart)
        {
            // Not from above the list on the page: that is at its start too, and stays.
            list.ScrollToIndex(0);
        }
    }

    private void Change(Func<List<Post>, string> edit)
    {
        var copy = new List<Post>(posts.Value);
        status.Value = edit(copy);
        posts.Value = copy;
    }

    private void Add(int index) => Change(l =>
    {
        var n = Math.Clamp(Demo.Number(batch.Value, 25), 1, 10_000);
        var i = Math.Clamp(index, 0, l.Count);
        l.InsertRange(i, Generate(n));
        return $"added {n} at {i}";
    });

    private void Remove(int index) => Change(l =>
    {
        var i = Math.Clamp(index, 0, l.Count);
        var n = Math.Clamp(Demo.Number(batch.Value, 25), 0, l.Count - i);
        l.RemoveRange(i, n);
        return $"removed {n} at {i}";
    });

    private void RemoveLast() => Remove(Math.Max(0, posts.Value.Count - Demo.Number(batch.Value, 25)));

    private void Jump()
    {
        var i = Demo.Number(jump.Value, 0);
        if (i < 0 || i >= list.Count)
        {
            status.Value = $"no post at index {i}";
            return;
        }

        list.ScrollToIndex(i, align.Value == "Center" ? ScrollAlign.Center : align.Value == "End" ? ScrollAlign.End : ScrollAlign.Start);
        status.Value = $"jumped to index {i}";
    }

    private void Forget()
    {
        saved[Page ? 1 : 0] = null;
        status.Value = "forgot the saved place: the next visit starts fresh";
    }

    private bool IsOpen(Post post)
    {
        _ = flips.Value;
        return expanded.Contains(post.Id);
    }

    private void Flip(Post post)
    {
        if (!expanded.Remove(post.Id))
        {
            expanded.Add(post.Id);
        }

        flips.Value++;
    }

    // Expanding or collapsing every post: the rows in view change size, rows out of view take their new size when
    // they come back, as their estimates are kept apart from their measurements.
    private void ToggleAll(bool open)
    {
        expanded.Clear();
        if (open)
        {
            foreach (var post in posts.Value)
            {
                if (post.Body.Length > 200)
                {
                    expanded.Add(post.Id);
                }
            }
        }

        flips.Value++;
    }

    private void ShowEdges(bool start, bool end) => edges.Value = start && end ? "at start and end" : start ? "at start" : end ? "at end" : "";

    private string RowStyle() => Page ? $"width:{width.Value}" : $"width:{width.Value};height:{height.Value}";

    private string Hud()
    {
        var w = range.Value;
        var moving = ready.Value && list.IsScrolling ? " · scrolling" : string.Empty;
        return $"{posts.Value.Count} posts · rendering {w.First}–{w.Last} ({w.Count}) · {edges.Value}{moving} · {status.Value}";
    }

    private List<Post> Generate(int count)
    {
        var posts = new List<Post>(count);
        for (var i = 0; i < count; i++)
        {
            var id = nextId++;
            var kind = random.Next(3);
            var words = kind == 2 ? random.Next(80, 160) : random.Next(8, 30);
            var body = new System.Text.StringBuilder();
            for (var w = 0; w < words; w++)
            {
                body.Append(w == 0 ? string.Empty : " ").Append(Words[random.Next(Words.Length)]);
            }

            posts.Add(new Post(
                id,
                Authors[random.Next(Authors.Length)],
                "Post " + id.ToString(CultureInfo.InvariantCulture),
                body.Append('.').ToString(),
                kind == 1 ? random.Next(120, 360) : 0));
        }

        return posts;
    }
}
