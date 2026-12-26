using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>What stays still when items are added, removed, resized or reflowed, in each anchor mode.</summary>
public class AnchoringTests
{
    public sealed record Item(int Id);

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static (TestRenderer R, TestElement Feed, VirtualList<Item> List) Render(
        Signal<IReadOnlyList<Item>> items, Action<VirtualList<Item>>? configure = null, double viewport = 500)
    {
        var list = new VirtualList<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 200,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        configure?.Invoke(list);
        var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, viewport));
        return (r, feed, list);
    }

    private static TestElement Row(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    private static int[] Ids(TestRenderer r) => r.FindAll("article p").Select(p => int.Parse(p.Text["item ".Length..])).ToArray();

    // Start shows the top of the last item even when that isn't the end of the list, as a chat's jump to a long message
    // does; End is the way to the end.
    [Theory]
    [InlineData(ScrollAlign.Start, 2900, 2900, false)]
    [InlineData(ScrollAlign.End, 3200, 3300, true)]
    public void After_a_jump_to_a_last_item_taller_than_the_view_Start_keeps_its_top_and_End_the_lists_end(
        ScrollAlign align, double measured, double added, bool atEnd)
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(30));
        var (r, feed, list) = Render(items, l => l.AnchorMode = VirtualAnchorMode.End);
        using var renderer = r;
        list.ScrollToIndex(29, align);
        Assert.Equal(2500, feed.ScrollTop);

        r.SetRect(Row(r, 29), new Rect(0, 0, 400, 800));
        Assert.Equal(measured, feed.ScrollTop);
        Assert.Equal(atEnd, list.IsAtEnd);

        items.Value = [.. items.Value, .. Items(1, firstId: 100)];
        Assert.Equal(added, feed.ScrollTop);
    }

    [Fact]
    public void Added_above_below_or_both_at_once_keeps_the_item_in_view_still()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 1000));
        var (r, feed, _) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 50_040);

        // Below only: nothing moves.
        items.Value = [.. items.Value, .. Items(30, firstId: 5000)];
        Assert.Equal(50_040, feed.ScrollTop);

        // Above only: the view moves down by what came in.
        items.Value = [.. Items(7, firstId: 0), .. items.Value];
        Assert.Equal(50_740, feed.ScrollTop);

        // Both in one change.
        items.Value = [.. Items(3, firstId: 100), .. items.Value, .. Items(9, firstId: 200)];
        Assert.Equal(51_040, feed.ScrollTop);
        Assert.Equal("item 1500", Row(r, 510).Text);
    }

    [Fact]
    public void Removed_above_moves_the_view_up_by_as_much()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, _) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 20_000);

        items.Value = items.Value.Skip(40).ToList();

        Assert.Equal(16_000, feed.ScrollTop);
        Assert.Equal("item 200", Row(r, 160).Text);
    }

    [Fact]
    public void When_the_item_at_the_top_goes_the_next_one_in_view_holds_its_place()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, _) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 20_030);

        // Item 200 is at the top (30px of it scrolled away); remove it and ten above it.
        items.Value = items.Value.Where(i => i.Id < 190 || i.Id > 200).ToList();

        // Item 201 started 70px below the top of the view, and still does.
        Assert.Equal(19_000 - 70, feed.ScrollTop);
        Assert.Equal("item 201", Row(r, 190).Text);
    }

    [Fact]
    public void When_everything_in_view_goes_the_view_stays_within_the_list()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var (r, feed, _) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 9_500);

        items.Value = Items(20, firstId: 5000);

        Assert.Equal(1500, feed.ScrollTop);
        Assert.Contains(5019, Ids(r));
    }

    [Fact]
    public void Default_mode_keeps_the_content_still_even_at_the_top()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100, firstId: 100));
        var (r, feed, _) = Render(items);
        using var renderer = r;

        items.Value = [.. Items(5, firstId: 0), .. items.Value];

        Assert.Equal(500, feed.ScrollTop);
        Assert.Equal("item 100", Row(r, 5).Text);
    }

    [Fact]
    public void Start_mode_at_the_top_shows_what_was_added_above()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100, firstId: 100));
        var (r, feed, list) = Render(items, l => l.AnchorMode = VirtualAnchorMode.Start);
        using var renderer = r;

        items.Value = [.. Items(5, firstId: 0), .. items.Value];
        Assert.Equal(0, feed.ScrollTop);
        Assert.Equal("item 0", Row(r, 0).Text);

        // Rows measured at the top don't push it either.
        r.SetRect(Row(r, 0), new Rect(0, 0, 400, 300));
        Assert.Equal(0, feed.ScrollTop);
        Assert.True(list.IsAtStart);
    }

    [Fact]
    public void Start_mode_away_from_the_top_keeps_the_content_still()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100, firstId: 100));
        var (r, feed, _) = Render(items, l => l.AnchorMode = VirtualAnchorMode.Start);
        using var renderer = r;
        r.Dispatch(feed, new DomEvent("wheel"));
        r.Scroll(feed, 0, 3000);

        items.Value = [.. Items(5, firstId: 0), .. items.Value];

        Assert.Equal(3500, feed.ScrollTop);
    }

    [Fact]
    public void End_mode_follows_the_end_until_the_user_scrolls_away()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var (r, feed, list) = Render(items, l => l.AnchorMode = VirtualAnchorMode.End);
        using var renderer = r;

        // It starts at the end, as a chat does.
        Assert.Equal(10_000 - 500, feed.ScrollTop);
        Assert.True(list.IsAtEnd);
        Assert.Contains(99, Ids(r));

        items.Value = [.. items.Value, .. Items(3, firstId: 100)];
        Assert.Equal(10_300 - 500, feed.ScrollTop);

        // A new message measured taller than its estimate: still at the end.
        r.SetRect(Row(r, 102), new Rect(0, 0, 400, 260));
        Assert.Equal(10_460 - 500, feed.ScrollTop);

        // Away from the end, new items below leave the view where it is.
        r.Dispatch(feed, new DomEvent("wheel"));
        r.Scroll(feed, 0, 4000);
        Assert.False(list.IsAtEnd);
        items.Value = [.. items.Value, .. Items(3, firstId: 200)];
        Assert.Equal(4000, feed.ScrollTop);

        // Back at the end, it follows again.
        r.Scroll(feed, 0, list.Sizes.Total - 500);
        items.Value = [.. items.Value, .. Items(1, firstId: 300)];
        Assert.Equal(list.Sizes.Total - 500, feed.ScrollTop);
    }

    [Fact]
    public void A_row_measured_for_the_first_time_across_the_top_edge_keeps_its_visible_part_still()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, _) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 5040);

        // Row 50 starts 40px above the view; its 100px was only an estimate, and it is really 340px.
        r.SetRect(Row(r, 50), new Rect(0, -40, 400, 340));

        Assert.Equal(5280, feed.ScrollTop);
    }

    [Fact]
    public void A_measured_row_across_the_top_edge_that_expands_grows_downwards()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, _) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 5040);
        r.SetRect(Row(r, 50), new Rect(0, -40, 400, 100));

        // The user expands it ("Show more"): its top stays put, the rest goes down.
        r.SetRect(Row(r, 50), new Rect(0, -40, 400, 400));

        Assert.Equal(5040, feed.ScrollTop);
    }

    [Fact]
    public void A_measured_row_across_the_top_edge_reflowed_at_a_new_width_keeps_its_top()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, list) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 5040);
        r.SetRect(Row(r, 50), new Rect(0, -40, 400, 100));
        var before = feed.ScrollTop - list.Sizes.OffsetOf(50);

        // Narrower: the row's text wraps onto more lines. Its top was measured, not estimated, so it stays.
        r.SetRect(Row(r, 50), new Rect(0, -40, 200, 160));

        Assert.Equal(before, feed.ScrollTop - list.Sizes.OffsetOf(50));
        Assert.Equal(160, list.Sizes.SizeAt(50));
    }

    [Fact]
    public void A_jump_aligned_to_the_end_stays_aligned_as_the_item_and_its_neighbours_are_measured()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, list) = Render(items);
        using var renderer = r;

        list.ScrollToIndex(500, ScrollAlign.End);
        Assert.Equal(50_100 - 500, feed.ScrollTop);

        // The item is really 400px (an image), and a row above it 30px.
        r.SetRect(Row(r, 500), new Rect(0, 0, 400, 400));
        r.SetRect(Row(r, 498), new Rect(0, 0, 400, 30));

        Assert.Equal(list.Sizes.OffsetOf(501) - 500, feed.ScrollTop);
    }

    // A scroll event as a browser sends it, with the document's own scroll height.
    private static void BrowserScroll(TestRenderer r, TestElement feed, double top, double scrollHeight) =>
        r.Scroll(feed, 0, top, scrollHeight: scrollHeight);

    [Fact]
    public void A_jump_to_the_end_cut_short_by_the_browser_still_lands_once_rows_are_measured()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, list) = Render(items);
        using var renderer = r;
        list.ScrollToIndex(999, ScrollAlign.End);

        // The last rows rendered smaller than their estimates: the document ends 150px sooner, and the browser stops there.
        BrowserScroll(r, feed, 99_500 - 150, 100_000 - 150);
        foreach (var i in new[] { 997, 998, 999 })
        {
            r.SetRect(Row(r, i), new Rect(0, 0, 400, 50));
        }

        Assert.Equal(list.Sizes.Total - 500, feed.ScrollTop);
        Assert.True(list.IsAtEnd);
    }

    [Fact]
    public void End_mode_keeps_following_when_new_rows_render_taller_than_estimated()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var (r, feed, list) = Render(items, l => l.AnchorMode = VirtualAnchorMode.End);
        using var renderer = r;
        items.Value = [.. items.Value, .. Items(2, firstId: 100)];
        Assert.Equal(10_200 - 500, feed.ScrollTop);

        // Before they are measured, the two new rows are 200px taller in the document than estimated.
        BrowserScroll(r, feed, 10_200 - 500, 10_400);
        Assert.True(list.IsAtEnd);

        r.SetRect(Row(r, 100), new Rect(0, 0, 400, 200));
        r.SetRect(Row(r, 101), new Rect(0, 0, 400, 200));
        Assert.Equal(10_400 - 500, feed.ScrollTop);
    }

    [Fact]
    public void Start_mode_wins_over_an_earlier_jump_when_items_are_added_at_the_top()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100, firstId: 100));
        var (r, feed, list) = Render(items, l => l.AnchorMode = VirtualAnchorMode.Start);
        using var renderer = r;
        list.ScrollToIndex(0);

        items.Value = [.. Items(3, firstId: 0), .. items.Value];
        r.SetRect(Row(r, 0), new Rect(0, 0, 400, 250));

        Assert.Equal(0, feed.ScrollTop);
    }

    [Fact]
    public void Going_to_the_end_in_End_mode_holds_it_there_from_wherever_the_user_was()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var (r, feed, list) = Render(items, l => l.Footer = new Slot(() => P("the end")));
        using var renderer = r;
        r.SetRect(r.Find("[data-virtual-list]").Children[^1], new Rect(0, 0, 400, 60));
        r.Dispatch(feed, new DomEvent("wheel"));
        r.Scroll(feed, 0, 3000);

        list.AnchorMode = VirtualAnchorMode.End;
        list.ScrollToIndex(99, ScrollAlign.End);

        // The very end: the footer shows too.
        Assert.Equal(10_060 - 500, feed.ScrollTop);
        Assert.True(list.IsAtEnd);

        // The rows there turn out taller than estimated, in the document first.
        BrowserScroll(r, feed, 10_060 - 500, 10_260);
        Assert.True(list.IsAtEnd);
        r.SetRect(Row(r, 99), new Rect(0, 0, 400, 300));
        Assert.Equal(10_260 - 500, feed.ScrollTop);

        items.Value = [.. items.Value, .. Items(20, firstId: 100)];
        Assert.Equal(12_260 - 500, feed.ScrollTop);

        // Until the user scrolls away.
        r.Dispatch(feed, new DomEvent("wheel"));
        r.Scroll(feed, 0, 4000);
        items.Value = [.. items.Value, .. Items(3, firstId: 200)];
        Assert.Equal(4000, feed.ScrollTop);
    }

    [Fact]
    public void Going_to_the_last_item_shows_the_item_when_the_footer_is_taller_than_the_view()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var (r, feed, list) = Render(items, l => l.Footer = new Slot(() => P("a long end")));
        using var renderer = r;
        r.SetRect(r.Find("[data-virtual-list]").Children[^1], new Rect(0, 0, 400, 700));

        list.ScrollToIndex(99, ScrollAlign.End);

        Assert.Equal(10_000 - 500, feed.ScrollTop);
    }

    [Fact]
    public void Going_to_the_start_in_Start_mode_holds_it_there_from_wherever_the_user_was()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100, firstId: 100));
        var (r, feed, list) = Render(items);
        using var renderer = r;
        r.Dispatch(feed, new DomEvent("wheel"));
        r.Scroll(feed, 0, 3000);

        list.AnchorMode = VirtualAnchorMode.Start;
        list.ScrollToIndex(0);
        Assert.Equal(0, feed.ScrollTop);

        items.Value = [.. Items(5), .. items.Value];
        r.SetRect(Row(r, 0), new Rect(0, 0, 400, 250));
        Assert.Equal(0, feed.ScrollTop);
        Assert.Equal("item 0", Row(r, 0).Text);
    }

    [Fact]
    public void A_held_alignment_ends_when_the_user_scrolls()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, list) = Render(items);
        using var renderer = r;
        list.ScrollToIndex(500, ScrollAlign.End);

        r.Dispatch(feed, new DomEvent("wheel"));
        r.Scroll(feed, 0, 40_000);
        r.SetRect(Row(r, 402), new Rect(0, 0, 400, 400));

        Assert.Equal(40_000, feed.ScrollTop);
    }

    [Fact]
    public void A_held_alignment_survives_the_content_moving_the_scroll_position()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, list) = Render(items);
        using var renderer = r;
        list.ScrollToIndex(999, ScrollAlign.End);

        // The browser stopped short (rows smaller than estimated), then images below made the document taller: the view
        // is now above the end, with no input from the user.
        r.Scroll(feed, 0, 99_400, scrollHeight: 100_200);
        r.SetRect(Row(r, 999), new Rect(0, 0, 400, 300));

        Assert.Equal(list.Sizes.Total - 500, feed.ScrollTop);
    }

    [Fact]
    public void End_mode_lets_go_when_the_user_scrolls_up_and_not_when_content_grows_below()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var (r, feed, list) = Render(items, l => l.AnchorMode = VirtualAnchorMode.End);
        using var renderer = r;

        // Content below grew in the document: same position, no longer at its end, still held.
        r.Scroll(feed, 0, 9500, scrollHeight: 10_300);
        Assert.True(list.IsAtEnd);

        // The user scrolls up.
        r.Dispatch(feed, new DomEvent("wheel"));
        r.Scroll(feed, 0, 9000, scrollHeight: 10_300);
        Assert.False(list.IsAtEnd);
    }

    [Fact]
    public void Rows_expanded_in_view_or_below_never_move_it_and_above_always_do()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, _) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 5000);
        foreach (var i in Enumerable.Range(48, 9))
        {
            r.SetRect(Row(r, i), new Rect(0, 0, 400, 100));
        }

        r.SetRect(Row(r, 52), new Rect(0, 0, 400, 350));
        Assert.Equal(5000, feed.ScrollTop);

        r.SetRect(Row(r, 48), new Rect(0, 0, 400, 30));
        Assert.Equal(4930, feed.ScrollTop);
    }

    [Fact]
    public void A_narrower_container_remeasures_rows_and_keeps_the_view_on_the_same_item()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, list) = Render(items);
        using var renderer = r;

        // The first rows measured at 400px wide, 150px each (fewer fit as they grow, so measure those still there).
        foreach (var row in r.FindAll("article").ToList())
        {
            if (row.IsConnected)
            {
                r.SetRect(row, new Rect(0, 0, 400, 150));
            }
        }

        Assert.Equal(150, list.Sizes.SizeAt(3));

        r.Scroll(feed, 0, 50_000 + 200);
        var top = list.Sizes.IndexAt(feed.ScrollTop);

        // Half as wide: the text reflows and rows get taller. The rows in view report it; rows 0–7 are far away and
        // can only go back to their estimates.
        r.SetRect(feed, new Rect(0, 0, 200, 500));
        foreach (var row in r.FindAll("article").ToList())
        {
            // Measuring one row moves the window, so a row of the first list may be gone by its turn.
            if (row.IsConnected)
            {
                r.SetRect(row, new Rect(0, 0, 200, 180));
            }
        }

        Assert.Equal(100, list.Sizes.SizeAt(3));
        Assert.Equal(top, list.Sizes.IndexAt(feed.ScrollTop));
        Assert.Equal(180, list.Sizes.SizeAt(top));
    }

    [Fact]
    public void A_taller_or_shorter_container_renders_more_or_fewer_rows_and_moving_it_changes_nothing()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, feed, list) = Render(items);
        using var renderer = r;
        r.Scroll(feed, 0, 10_000);
        var before = list.Window;

        r.SetRect(feed, new Rect(0, 0, 400, 900));
        Assert.Equal(before.First, list.Window.First);
        Assert.True(list.Window.Last > before.Last);

        r.SetRect(feed, new Rect(0, 0, 400, 300));
        Assert.True(list.Window.Last < before.Last);

        // Moved on the page (a banner opened above it), same size: rows and scroll stay as they are.
        var window = list.Window;
        r.SetRect(feed, new Rect(96, 64, 400, 300));
        Assert.Equal(window, list.Window);
        Assert.Equal(10_000, feed.ScrollTop);
    }
}
