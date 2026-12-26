using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>IsScrolling, scroll-seek placeholders, and a list brought back as the user left it.</summary>
public class ScrollingAndStateTests
{
    public sealed record Item(int Id);

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static VirtualList<Item> List(Func<IReadOnlyList<Item>> items, Action<VirtualList<Item>>? configure = null)
    {
        var list = new VirtualList<Item>
        {
            Items = items,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 200,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        configure?.Invoke(list);
        return list;
    }

    private static TestElement Scroller(TestRenderer r) => r.Find("[data-virtual-list]");

    private static int[] Indexes(TestRenderer r) =>
        r.FindAll("article").Select(a => int.Parse(a.GetAttribute("data-index")!)).ToArray();

    private static VirtualList<Item> Seeking(Func<IReadOnlyList<Item>> items) => List(items, l =>
    {
        l.ScrollSeekPlaceholder = new Slot<int>(i => Div(Class("seek"), "~" + i));
        l.ScrollSeekVelocity = 4000;
        l.ScrollIdleMs = 150;
    });

    [Fact]
    public void IsScrolling_is_true_while_scroll_events_come_and_false_once_they_stop()
    {
        var items = Items(1000);
        var list = List(() => items);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        Assert.False(list.IsScrolling);

        r.Scroll(feed, 0, 100);
        Assert.True(list.IsScrolling);

        // Another event inside the span keeps it going for one more span.
        r.AdvanceTime(100);
        r.Scroll(feed, 0, 200);
        r.AdvanceTime(60);
        Assert.True(list.IsScrolling);

        r.AdvanceTime(150);
        Assert.False(list.IsScrolling);
    }

    [Fact]
    public void A_fling_shows_placeholders_of_the_known_sizes_and_rows_come_back_when_it_slows()
    {
        var items = Items(10_000);
        var list = Seeking(() => items);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.SetRect(r.Find("article[data-index=\"3\"]"), new Rect(0, 300, 400, 140));

        // 4,900px within one span of 150ms: far above 4000px/s (600px per span).
        r.Scroll(feed, 0, 100);
        r.Scroll(feed, 0, 5000);
        Assert.True(list.IsSeeking);
        Assert.Equal(r.FindAll("article").Count, r.FindAll(".seek").Count);
        Assert.Empty(r.FindAll("article p"));
        Assert.Equal("height:100px", r.Find("article[data-index=\"50\"]").GetAttribute("style"));

        // A placeholder isn't measured: its box says nothing of the row's size.
        r.SetRect(r.Find("article[data-index=\"50\"]"), new Rect(0, 0, 400, 30));
        Assert.Equal(100, list.Sizes.SizeAt(50));

        // Still moving fast in the next span: still placeholders.
        r.AdvanceTime(150);
        Assert.True(list.IsSeeking);

        // A span without scrolling: scrolling stopped, and the rows are built.
        r.AdvanceTime(150);
        Assert.False(list.IsSeeking);
        Assert.False(list.IsScrolling);
        Assert.Empty(r.FindAll(".seek"));
        Assert.Equal("item 50", r.Find("article[data-index=\"50\"]").Text);

        // Going back over the measured row: its measured size held while it was a placeholder.
        r.Scroll(feed, 0, 0);
        Assert.Equal(140, list.Sizes.SizeAt(3));
    }

    [Fact]
    public void A_fling_that_slows_below_a_quarter_of_the_speed_brings_the_rows_back_while_still_scrolling()
    {
        var items = Items(10_000);
        var list = Seeking(() => items);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        r.Scroll(feed, 0, 0);
        r.Scroll(feed, 0, 3000);
        Assert.True(list.IsSeeking);
        r.AdvanceTime(150);
        Assert.True(list.IsSeeking);

        // 100px in a span: under a quarter of 600px.
        r.Scroll(feed, 0, 3100);
        r.AdvanceTime(150);
        Assert.False(list.IsSeeking);
        Assert.True(list.IsScrolling);
        Assert.Empty(r.FindAll(".seek"));
    }

    [Fact]
    public void Slow_scrolling_never_shows_placeholders()
    {
        var items = Items(1000);
        var list = Seeking(() => items);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        for (var top = 0; top <= 1000; top += 100)
        {
            r.Scroll(feed, 0, top);
            r.AdvanceTime(50);
            Assert.False(list.IsSeeking);
        }

        Assert.Empty(r.FindAll(".seek"));
    }

    [Fact]
    public void Taking_the_placeholder_away_mid_fling_shows_rows()
    {
        var items = Items(10_000);
        var list = Seeking(() => items);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 0);
        r.Scroll(feed, 0, 5000);
        Assert.NotEmpty(r.FindAll(".seek"));

        list.ScrollSeekPlaceholder = null;
        r.Scroll(feed, 0, 5100);

        Assert.Empty(r.FindAll(".seek"));
        Assert.Equal("item 51", r.Find("article[data-index=\"51\"]").Text);
    }

    [Fact]
    public void Without_a_placeholder_a_fling_keeps_the_rows()
    {
        var items = Items(10_000);
        var list = List(() => items);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        r.Scroll(feed, 0, 0);
        r.Scroll(feed, 0, 9000);
        r.AdvanceTime(150);

        Assert.False(list.IsSeeking);
        Assert.Equal("item 90", r.Find("article[data-index=\"90\"]").Text);
    }

    [Fact]
    public void GetState_and_InitialState_bring_back_the_sizes_and_the_place()
    {
        var items = Items(1000);
        var first = List(() => items);
        VirtualListState state;
        using (var r = TestRenderer.Render(first))
        {
            var feed = Scroller(r);
            r.SetRect(feed, new Rect(0, 0, 400, 500));
            r.SetRect(r.Find("article[data-index=\"2\"]"), new Rect(0, 200, 400, 420));
            r.Scroll(feed, 0, 5350);
            state = first.GetState();
        }

        // Row 50 starts at 5000 + 320 (row 2 grew by 320): the view starts 30px into it.
        Assert.Equal(50, state.TopKey);
        Assert.Equal(30, state.TopOffset);
        Assert.True(state.MeasuredCount >= 1);

        var second = List(() => items, l => l.InitialState = state);
        using var again = TestRenderer.Render(second);
        Assert.Equal(420, second.Sizes.SizeAt(2));
        Assert.Equal(5350, Scroller(again).ScrollTop);
        Assert.Contains(50, Indexes(again));
    }

    [Fact]
    public void A_saved_place_whose_item_went_starts_at_InitialItemIndex()
    {
        var items = Items(1000);
        var first = List(() => items);
        VirtualListState state;
        using (var r = TestRenderer.Render(first))
        {
            r.SetRect(Scroller(r), new Rect(0, 0, 400, 500));
            r.Scroll(Scroller(r), 0, 5000);
            state = first.GetState();
        }

        var fewer = Items(40);
        var second = List(() => fewer, l =>
        {
            l.InitialState = state;
            l.InitialItemIndex = 10;
        });
        using var again = TestRenderer.Render(second);

        Assert.Equal(1000, Scroller(again).ScrollTop);
    }

    [Fact]
    public void The_state_of_an_empty_list_has_no_top_item()
    {
        var list = List(() => Array.Empty<Item>());
        using var r = TestRenderer.Render(list);

        var state = list.GetState();

        Assert.Null(state.TopKey);
        Assert.Equal(0, state.MeasuredCount);
    }

    [Fact]
    public void A_saved_place_in_paged_data_waits_for_its_page()
    {
        ItemsProvider<Item> provider = (start, count, _) =>
            Task.FromResult(new ItemsPage<Item>(Items(Math.Min(count, 500 - start), start), 500));
        VirtualList<Item> Paged(VirtualListState? state) => new()
        {
            ItemsProvider = provider,
            DefaultSize = 50,
            InitialState = state,
            Row = new Slot<Item>(i => Span("item " + i.Id)),
        };

        var first = Paged(null);
        VirtualListState saved;
        using (var r = TestRenderer.Render(first))
        {
            r.SetRect(Scroller(r), new Rect(0, 0, 400, 500));
            r.Scroll(Scroller(r), 0, 6010);
            saved = first.GetState();
        }

        Assert.Equal(120, saved.TopKey);
        using var again = TestRenderer.Render(Paged(saved));

        Assert.Equal(6010, Scroller(again).ScrollTop);
        Assert.Equal("item 120", again.Find("[data-index=\"120\"]").Text);
    }

    [Fact]
    public void Focus_moving_to_content_of_the_list_outside_the_rows_lets_a_kept_row_go()
    {
        var items = Items(1000);
        var list = List(() => items, l => l.Header = new Slot(() => Button("header button")));
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        var row = r.Find("article[data-index=\"3\"]");
        r.Focus(row);
        r.Scroll(feed, 0, 5000);
        Assert.True(row.IsConnected);

        r.Focus(r.Find("button"));

        Assert.False(row.IsConnected);
    }

    [Fact]
    public void Rows_measured_in_one_update_are_laid_out_once_with_every_size()
    {
        var items = Items(1000);
        var ranges = new List<ItemRange>();
        var list = List(() => items, l => l.OnRangeChanged = ranges.Add);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        ranges.Clear();

        // Seven rows report at once, as a ResizeObserver callback delivers them: each 50px instead of 100px.
        Scheduler.Batch(() =>
        {
            for (var i = 0; i < 7; i++)
            {
                r.SetRect(r.Find($"article[data-index=\"{i}\"]"), new Rect(0, i * 50, 400, 50));
            }
        });

        Assert.Equal(1000 * 100 - (7 * 50), list.Sizes.Total);
        Assert.Equal(new ItemRange(0, 8), Assert.Single(ranges));

        // The rest of the overscan just after: rows added while a browser measures aren't measured before it paints.
        r.AdvanceTime(1);
        Assert.Equal(new[] { new ItemRange(0, 8), new ItemRange(0, 10) }, ranges);
    }

    [Fact]
    public void A_list_that_went_reports_nothing_more_whatever_it_is_told()
    {
        var items = Items(1000);
        var ranges = new List<ItemRange>();
        var list = List(() => items, l => l.OnRangeChanged = ranges.Add);
        var shown = new Signal<bool>(true);
        using var r = TestRenderer.Render(new Host(() => Div(When(() => shown.Value, () => Div(list)))));
        r.SetRect(Scroller(r), new Rect(0, 0, 400, 500));
        shown.Value = false;
        ranges.Clear();

        list.ScrollToIndex(500);
        list.Refresh();
        r.AdvanceTime(1);

        Assert.Empty(ranges);
    }

    private sealed class Host(Func<Node> build) : Component
    {
        protected override Node Build() => build();
    }
}
