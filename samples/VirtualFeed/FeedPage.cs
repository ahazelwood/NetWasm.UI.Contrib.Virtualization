using System;
using System.Collections.Generic;
using System.Globalization;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NwUi.Contrib.Virtual;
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
public sealed class FeedPage : Component
{
    private static readonly string[] Authors = ["Ada", "Grace", "Linus", "Barbara", "Ken", "Margaret", "Alan", "Frances"];

    private static readonly string[] Words =
        "the a list of items renders only what is in view while each row is measured and its size kept so scrolling stays smooth and nothing jumps when images load above the reader"
            .Split(' ');

    // The feed as the user left it, one per mode: switching tabs and back brings it back (GetState, InitialState).
    private static readonly Saved?[] saved = new Saved?[2];

    // Expanded posts, by id: a card scrolled away and back is built again and must open as it was.
    private HashSet<int> expanded = new();
    private Random random = new(20261220);
    private readonly bool page;
    private int nextId;

    private sealed record Saved(IReadOnlyList<Post> Posts, VirtualListState State, HashSet<int> Expanded, Random Random, int NextId, string Hold);

    /// <param name="page">Scroll with the page (<see cref="VirtualList{T}.ScrollsWithPage"/>) instead of in a box.</param>
    public FeedPage(bool page = false) => this.page = page;

    protected override Node Build()
    {
        var back = saved[page ? 1 : 0];
        if (back is not null)
        {
            expanded = back.Expanded;
            random = back.Random;
            nextId = back.NextId;
        }

        var posts = new Signal<IReadOnlyList<Post>>(back?.Posts ?? Generate(10_000));
        var seekOn = new Signal<bool>(false);
        var batch = new Signal<string>("25");
        var at = new Signal<string>("100");
        var jump = new Signal<string>("5000");
        var align = new Signal<string>("Start");
        var anchor = new Signal<string>(back?.Hold ?? "None");
        var width = new Signal<string>("42rem");
        var height = new Signal<string>("70vh");
        var shifted = new Signal<bool>(false);
        var range = new Signal<ItemRange>(ItemRange.Empty);
        var edges = new Signal<string>("at start");
        var status = new Signal<string>(string.Empty);

        VirtualList<Post>? list = null;
        list = new VirtualList<Post>
        {
            Items = () => posts.Value,
            Key = p => p.Id,
            EstimatedSize = p => p.ImageHeight > 0 ? 160 + p.ImageHeight : p.Body.Length > 400 ? 200 : 120,
            Overscan = 600,
            Label = "Posts",
            ScrollsWithPage = page,
            Header = new Slot(() => Div(Class("feed-header"), Strong(page ? "Your feed, scrolling with the page" : "Your feed"))),
            Footer = new Slot(() => Div(Class("feed-footer"), "You're all caught up.")),
            Row = new Slot<Post>(post => Card(post)),
            EmptyContent = new Slot(() => P(Class("empty"), "No posts.")),
            Attributes = [Class("feed")],
            InitialState = back?.State,
            OnRangeChanged = w => range.Value = w,
            OnEdgesChanged = (start, end) => edges.Value = start && end ? "at start and end" : start ? "at start" : end ? "at end" : "",
        };

        // The mode applies from the next change on, as soon as it is picked.
        _ = new Effect(() => list.AnchorMode = Demo.Mode(anchor.Value));

        // Light placeholders while the feed is flung fast: on and off at any time.
        var seekSlot = new Slot<int>(i => Div(Class("seek"), Span(Class("seek-line")), Span(Class("seek-line short"))));
        _ = new Effect(() => list.ScrollSeekPlaceholder = seekOn.Value ? seekSlot : null);

        OnCleanup(() => saved[page ? 1 : 0] = new Saved(posts.Peek(), list.GetState(), expanded, random, nextId, anchor.Peek()));

        int Number(Signal<string> s, int fallback) =>
            int.TryParse(s.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

        void Change(Func<List<Post>, string> edit)
        {
            list!.AnchorMode = Demo.Mode(anchor.Value);
            var copy = new List<Post>(posts.Value);
            status.Value = edit(copy);
            posts.Value = copy;
        }

        void Add(int index) => Change(l =>
        {
            var n = Math.Clamp(Number(batch, 25), 1, 10_000);
            var i = Math.Clamp(index, 0, l.Count);
            l.InsertRange(i, Generate(n));
            return $"added {n} at {i}";
        });

        void Remove(int index) => Change(l =>
        {
            var i = Math.Clamp(index, 0, l.Count);
            var n = Math.Clamp(Number(batch, 25), 0, l.Count - i);
            l.RemoveRange(i, n);
            return $"removed {n} at {i}";
        });

        void Jump()
        {
            var i = Number(jump, 0);
            if (i < 0 || i >= list!.Count)
            {
                status.Value = $"no post at {i}";
                return;
            }

            list.ScrollToIndex(i, align.Value == "Center" ? ScrollAlign.Center : align.Value == "End" ? ScrollAlign.End : ScrollAlign.Start);
            status.Value = $"jumped to {i}";
        }

        var controls = Div(
            Class(page ? "controls sticky" : "controls"),
            // Three groups, each a labelled row: what to change, where to go, how the box is laid out.
            Div(
                Class("bar"),
                Span(Class("bar-title"), "Items"),
                Label(Class("field"), "Batch", Input(Class("num"), Attr("inputmode", "numeric"), Spread(Bind(batch)))),
                Div(
                    Class("seg"),
                    Button(Type("button"), OnClick(() => Add(0)), "Prepend"),
                    Button(Type("button"), OnClick(() => Add(int.MaxValue)), "Append")),
                Label(Class("field"), "at index", Input(Class("num"), Attr("inputmode", "numeric"), Spread(Bind(at)))),
                Div(
                    Class("seg"),
                    Button(Type("button"), OnClick(() => Add(Number(at, 0))), "Insert"),
                    Button(Type("button"), Class("danger"), OnClick(() => Remove(Number(at, 0))), "Remove")),
                Div(
                    Class("seg"),
                    Button(Type("button"), Class("danger"), OnClick(() => Remove(0)), "Remove first"),
                    Button(Type("button"), Class("danger"), OnClick(() => Remove(Math.Max(0, posts.Value.Count - Number(batch, 25)))), "Remove last"))),
            Div(
                Class("bar"),
                Span(Class("bar-title"), "Navigate"),
                Label(Class("field"), "Go to", Input(Class("num"), Attr("inputmode", "numeric"), Spread(Bind(jump)))),
                Select(Attr("aria-label", "Align"), Spread(Bind(align)), Option("Start"), Option("Center"), Option("End")),
                Button(Type("button"), Class("primary"), OnClick(Jump), "Go"),
                Div(
                    Class("seg"),
                    Button(Type("button"), OnClick(() => list!.ScrollToIndex(0)), "Top"),
                    Button(Type("button"), OnClick(() => list!.ScrollToIndex(list.Count - 1, ScrollAlign.End)), "End")),
                Demo.HoldPicker(anchor)),
            Div(
                Class("bar"),
                Span(Class("bar-title"), "Layout"),
                Label(Class("field"), "Width", Select(Spread(Bind(width)), Option("42rem"), Option("28rem"), Option("20rem"), Option("100%"))),
                page ? Spread() : Label(Class("field"), "Height", Select(Spread(Bind(height)), Option("70vh"), Option("40vh"), Option("90vh"), Option("300px"))),
                Button(Type("button"), OnClick(() => shifted.Value = !shifted.Value), "Shift layout"),
                Div(
                    Class("seg"),
                    Button(Type("button"), OnClick(() => ToggleAll(posts.Value, true)), "Expand all"),
                    Button(Type("button"), OnClick(() => ToggleAll(posts.Value, false)), "Collapse all")),
                Label(Class("check"), Input(Type("checkbox"), Spread(Bind(seekOn))), "Placeholders when flung"),
                Button(
                    Type("button"),
                    Class("quiet"),
                    OnClick(() =>
                    {
                        saved[page ? 1 : 0] = null;
                        status.Value = "forgot the saved place: the next visit starts fresh";
                    }),
                    "Forget saved place")),
            Output(
                Attr("id", "hud"),
                Text(() =>
                {
                    var w = range.Value;
                    var moving = list.IsScrolling ? " · scrolling" : string.Empty;
                    return $"{posts.Value.Count} posts · rendering {w.First}–{w.Last} ({w.Count}) · {edges.Value}{moving} · {status.Value}";
                })));

        if (page)
        {
            // In the page, the fixed bar and the sticky controls cover the top of the window: a jump lands below them.
            OnResize(controls, rect => list.ScrollPaddingStart = rect.Height + TopBarHeight);
        }

        return Div(
            Class("page"),
            controls,
            Div(Class(() => shifted.Value ? "shift on" : "shift")),
            Div(
                Class(() => shifted.Value ? "row shifted" : "row"),
                Style(() => page ? $"width:{width.Value}" : $"width:{width.Value};height:{height.Value}"),
                list),
            page ? P(Class("after-list"), "Content after the list: the page goes on.") : Spread());
    }

    // Expanding or collapsing every post: the rows in view change size, rows out of view take their new size when
    // they come back, as their estimates are kept apart from their measurements.
    private void ToggleAll(IReadOnlyList<Post> posts, bool open)
    {
        if (!open)
        {
            expanded.Clear();
        }
        else
        {
            foreach (var post in posts)
            {
                if (post.Body.Length > 200)
                {
                    expanded.Add(post.Id);
                }
            }
        }

        allVersion.Value++;
    }

    private readonly Signal<int> allVersion = new(0);

    // The demo's fixed bar: 2.9rem (index.html's --bar) at 16px.
    private const double TopBarHeight = 2.9 * 16;

    private static Element Output(params Content[] content) => El("output", content);

    private Content Card(Post post)
    {
        var image = post.ImageHeight > 0 ? new Signal<bool>(false) : null;
        if (image is not null)
        {
            // The image "loads" a moment after the card renders, as a real one over the network would.
            After(400 + post.Id % 7 * 150, () => image.Value = true);
        }

        var collapsible = post.Body.Length > 200;
        // The set holds the state; the signals only say when to read it again.
        var flipped = new Signal<int>(0);
        bool IsOpen()
        {
            _ = allVersion.Value;
            _ = flipped.Value;
            return expanded.Contains(post.Id);
        }

        void Toggle()
        {
            var next = !IsOpen();
            if (next)
            {
                expanded.Add(post.Id);
            }
            else
            {
                expanded.Remove(post.Id);
            }

            flipped.Value++;
        }

        return Div(
            Class("card"),
            Attr("data-kind", post.ImageHeight > 0 ? "image" : post.Body.Length > 400 ? "long" : "text"),
            H3(post.Title),
            Div(Class("meta"), $"#{post.Id} · {post.Author}"),
            P(Text(() => !collapsible || IsOpen() ? post.Body : post.Body.Substring(0, 200) + "…")),
            collapsible
                ? Button(
                    Type("button"),
                    Class("toggle"),
                    Attr("aria-expanded", () => IsOpen() ? "true" : "false"),
                    OnClick(Toggle),
                    Text(() => IsOpen() ? "Show less" : "Show more"))
                : Spread(),
            image is null
                ? Spread()
                : When(
                    () => image.Value,
                    () => Img(Src(Svg(post)), Alt("Picture of post " + post.Id), Attr("height", Num(post.ImageHeight))),
                    () => Div(Class("loading"))));
    }

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    // A flat coloured picture, so the sample needs no image files or network.
    private static string Svg(Post post) =>
        "data:image/svg+xml;utf8," +
        "%3Csvg xmlns='http://www.w3.org/2000/svg' width='600' height='" + Num(post.ImageHeight) + "'%3E" +
        "%3Crect width='100%25' height='100%25' fill='hsl(" + Num(post.Id * 37 % 360) + ",55%25,70%25)'/%3E%3C/svg%3E";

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
                "Post " + Num(id),
                body.Append('.').ToString(),
                kind == 1 ? random.Next(120, 360) : 0));
        }

        return posts;
    }
}
