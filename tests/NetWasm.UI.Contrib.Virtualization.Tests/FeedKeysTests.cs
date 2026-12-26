using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>The feed pattern's keys (WAI-ARIA APG): Page Down and Page Up between articles, Ctrl+Home and Ctrl+End out.</summary>
public class FeedKeysTests
{
    public sealed record Item(int Id);

    private static List<Item> Items(int count) => Enumerable.Range(0, count).Select(i => new Item(i)).ToList();

    private static VirtualList<Item> List(IReadOnlyList<Item> items, Action<VirtualList<Item>>? configure = null)
    {
        var list = new VirtualList<Item>
        {
            Items = () => items,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 0,
            InitialViewport = 500,
            Row = new Slot<Item>(i => Span("item " + i.Id)),
        };
        configure?.Invoke(list);
        return list;
    }

    // A feed between two buttons, which the feed is told about before it is built.
    private sealed class Page(Component feed, Action<Element, Element>? exits = null) : Component
    {
        protected override Node Build()
        {
            var before = Button(Id("before"), "Before");
            var after = Button(Id("after"), "After");
            exits?.Invoke(before, after);
            return Div(before, feed.Render(), after);
        }
    }

    private static TestElement Article(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    private static string? FocusedIndex(TestRenderer r) => r.Focused?.GetAttribute("data-index");

    private static string Format(int index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // The highest index rendered, checking that the one after it isn't.
    private static int LastRendered(TestRenderer r)
    {
        var last = r.FindAll("article[data-index]").Max(a => int.Parse(a.GetAttribute("data-index")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Empty(r.FindAll($"article[data-index=\"{last + 1}\"]"));
        return last;
    }

    // A key on the focused element. The test host moves focus without the focusin a browser fires, so this fires it,
    // as the feed learns which article has focus from it.
    private static void Press(TestRenderer r, string key, EventModifiers modifiers = EventModifiers.None)
    {
        var from = r.Focused!;
        r.KeyDown(from, key, modifiers);
        if (r.Focused is { } to && to.GetAttribute("data-index") != from.GetAttribute("data-index"))
        {
            r.Focus(to);
        }
    }

    [Fact]
    public void Page_Down_and_Page_Up_move_focus_between_articles_and_stop_at_the_ends()
    {
        using var r = TestRenderer.Render(List(Items(100)));
        r.Focus(Article(r, 0));

        Press(r, "PageDown");
        Assert.Equal("1", FocusedIndex(r));
        Press(r, "PageDown");
        Assert.Equal("2", FocusedIndex(r));
        Press(r, "PageUp");
        Assert.Equal("1", FocusedIndex(r));
        Press(r, "PageUp");
        Press(r, "PageUp");
        Assert.Equal("0", FocusedIndex(r));

        // With Ctrl, Alt or Meta it is the browser's key again, as the list doesn't take it from the page.
        Press(r, "PageDown", EventModifiers.Ctrl);
        Assert.Equal("0", FocusedIndex(r));
    }

    [Fact]
    public void Page_Down_from_content_inside_an_article_moves_to_the_next_article()
    {
        using var r = TestRenderer.Render(List(Items(100)));
        var inside = r.Find("article[data-index=\"3\"] span");
        r.Focus(inside);

        r.KeyDown(inside, "PageDown");

        Assert.Equal("4", FocusedIndex(r));
    }

    [Fact]
    public void Page_Down_to_an_article_that_is_not_rendered_jumps_to_it_and_focuses_it()
    {
        using var r = TestRenderer.Render(List(Items(10_000)));
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 5000);
        r.Focus(Article(r, 50));

        // Back at the top: article 50 is kept for its focus, and 51 isn't on the page.
        r.Scroll(feed, 0, 0);
        Assert.Empty(r.FindAll("article[data-index=\"51\"]"));

        Press(r, "PageDown");

        Assert.Equal("51", FocusedIndex(r));
        Assert.Equal(5100, feed.ScrollTop);
    }

    [Fact]
    public void Ctrl_Home_and_Ctrl_End_move_focus_to_the_elements_named_before_and_after_the_feed()
    {
        var list = List(Items(100));
        using var r = TestRenderer.Render(new Page(list, (before, after) =>
        {
            list.BeforeFeed = before;
            list.AfterFeed = after;
        }));
        r.Focus(Article(r, 2));

        Press(r, "End", EventModifiers.Ctrl);
        Assert.Equal("after", r.Focused?.GetAttribute("id"));

        r.Focus(Article(r, 2));
        Press(r, "Home", EventModifiers.Ctrl);
        Assert.Equal("before", r.Focused?.GetAttribute("id"));
    }

    [Fact]
    public void Without_elements_named_Ctrl_Home_and_Ctrl_End_leave_focus_where_it_is()
    {
        using var r = TestRenderer.Render(new Page(List(Items(100))));
        r.Focus(Article(r, 2));

        Press(r, "End", EventModifiers.Ctrl);
        Press(r, "Home", EventModifiers.Ctrl);

        Assert.Equal("2", FocusedIndex(r));
    }

    [Fact]
    public void FeedKeys_off_leaves_the_keys_to_the_page_and_the_articles()
    {
        using var r = TestRenderer.Render(List(Items(100), l => l.FeedKeys = false));
        r.Focus(Article(r, 0));

        Press(r, "PageDown");

        Assert.Equal("0", FocusedIndex(r));
    }

    [Fact]
    public void Page_Down_with_focus_outside_any_article_does_nothing()
    {
        using var r = TestRenderer.Render(List(Items(100), l => l.Header = new Slot(() => Button(Id("top"), "Top"))));
        var top = r.Find("#top");
        r.Focus(top);

        r.KeyDown(top, "PageDown");

        Assert.Equal("top", r.Focused?.GetAttribute("id"));
    }

    [Fact]
    public void A_grid_moves_focus_from_item_to_item_across_its_lines()
    {
        var items = Items(1000);
        var grid = new VirtualGrid<Item>
        {
            Items = () => items,
            Key = i => i.Id,
            Columns = 4,
            EstimatedLineSize = 100,
            Overscan = 0,
            InitialViewport = 500,
            Cell = new Slot<Item>(i => Span("cell " + i.Id)),
        };
        using var r = TestRenderer.Render(new Page(grid, (before, after) => grid.AfterFeed = after));

        // The last item of the first line, then the first of the second.
        r.Focus(Article(r, 3));
        Press(r, "PageDown");
        Assert.Equal("4", FocusedIndex(r));
        Press(r, "PageUp");
        Assert.Equal("3", FocusedIndex(r));

        // The item after the last one rendered is rendered once the grid jumps to it.
        var last = LastRendered(r);
        r.Focus(Article(r, last));
        Press(r, "PageDown");
        Assert.Equal(Format(last + 1), FocusedIndex(r));
        var item = r.Focused!;

        Press(r, "End", EventModifiers.Ctrl);
        Assert.Equal("after", r.Focused?.GetAttribute("id"));

        // Focus went out of the grid (the browser's focusout from the item): no item holds it, so Page Down from
        // elsewhere in the grid does nothing.
        r.Dispatch(item, new DomEvent("focusout"));
        r.Focus(r.Find("#before"));
        r.KeyDown(r.Find("[data-virtual-grid]"), "PageDown");
        Assert.Equal("before", r.Focused?.GetAttribute("id"));
    }

    [Fact]
    public void A_grid_with_FeedKeys_off_leaves_the_keys_alone()
    {
        var items = Items(100);
        using var r = TestRenderer.Render(new VirtualGrid<Item>
        {
            Items = () => items,
            Key = i => i.Id,
            Columns = 4,
            InitialViewport = 500,
            FeedKeys = false,
        });
        r.Focus(Article(r, 0));

        Press(r, "PageDown");

        Assert.Equal("0", FocusedIndex(r));
    }

    [Fact]
    public void A_masonry_moves_focus_from_tile_to_tile_and_out()
    {
        var items = Items(1000);
        var masonry = new VirtualMasonry<Item>
        {
            Items = () => items,
            Key = i => i.Id,
            Lanes = 3,
            InitialWidth = 600,
            InitialViewport = 500,
            DefaultSize = 100,
            Overscan = 0,
            Item = new Slot<Item>(i => Span("tile " + i.Id)),
        };
        using var r = TestRenderer.Render(new Page(masonry, (before, after) => masonry.BeforeFeed = before));
        r.Focus(Article(r, 0));

        Press(r, "PageDown");
        Assert.Equal("1", FocusedIndex(r));
        Press(r, "PageUp");
        Assert.Equal("0", FocusedIndex(r));

        // The tile after the last one rendered is rendered once the masonry jumps to it.
        var last = LastRendered(r);
        r.Focus(Article(r, last));
        Press(r, "PageDown");
        Assert.Equal(Format(last + 1), FocusedIndex(r));

        Press(r, "Home", EventModifiers.Ctrl);
        Assert.Equal("before", r.Focused?.GetAttribute("id"));
    }

    [Fact]
    public void A_masonry_with_FeedKeys_off_leaves_the_keys_alone()
    {
        var items = Items(100);
        using var r = TestRenderer.Render(new VirtualMasonry<Item>
        {
            Items = () => items,
            Key = i => i.Id,
            Lanes = 3,
            InitialWidth = 600,
            InitialViewport = 500,
            FeedKeys = false,
        });
        r.Focus(Article(r, 0));

        Press(r, "PageDown");

        Assert.Equal("0", FocusedIndex(r));
    }

    [Fact]
    public void An_article_in_view_that_takes_focus_stays_put_while_items_above_it_grow()
    {
        using var r = TestRenderer.Render(List(Items(1000)));
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 1000);
        r.Focus(Article(r, 12));

        Press(r, "PageDown");
        Assert.Equal("13", FocusedIndex(r));
        Assert.Equal(1000, feed.ScrollTop);

        // A picture loads in the article above, which is in view too: 300px that would push the focused one out.
        r.SetRect(Article(r, 11), new Rect(0, 100, 400, 400));
        Assert.Equal(1300, feed.ScrollTop);

        // The user scrolls on: from then on it is the top of the view that stays.
        r.Dispatch(feed, new DomEvent("wheel"));
        r.SetRect(Article(r, 14), new Rect(0, 400, 400, 400));
        Assert.Equal(1300, feed.ScrollTop);
    }

    [Theory]
    [InlineData("PageDown", 14, 15, 1500)]
    [InlineData("PageUp", 11, 10, 1000)]
    public void An_article_not_wholly_in_view_goes_to_the_start_and_is_held_there(string key, int from, int to, double top)
    {
        using var r = TestRenderer.Render(List(Items(1000)));
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 1050);
        r.Focus(Article(r, from));

        Press(r, key);

        Assert.Equal(Format(to), FocusedIndex(r));
        Assert.Equal(top, feed.ScrollTop);
    }

    [Fact]
    public void In_a_feed_that_scrolls_with_the_page_moving_focus_to_an_article_in_view_leaves_the_page_where_it_is()
    {
        using var r = TestRenderer.Render(List(Items(1000), l => l.ScrollsWithPage = true));
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 100_000));

        // Before the page's first scroll event its position isn't known: moving focus doesn't move it.
        r.Focus(Article(r, 0));
        Press(r, "PageDown");
        Assert.Equal("1", FocusedIndex(r));
        Assert.Equal(0, r.WindowScrollTop);

        r.SetRect(feed, new Rect(0, -1000, 400, 100_000));
        r.ScrollWindow(0, 1000, 500);
        r.Focus(Article(r, 12));
        Press(r, "PageDown");
        Assert.Equal("13", FocusedIndex(r));
        Assert.Equal(1000, r.WindowScrollTop);

        // One further down goes to the start. That it is then held is for the browser check: this host sends the window
        // its events last, also those listened for in the capture phase, so here the key lets the article go again.
        r.Focus(Article(r, 14));
        Press(r, "PageDown");
        Assert.Equal("15", FocusedIndex(r));
        Assert.Equal(1500, r.WindowScrollTop);
    }

    [Fact]
    public void A_grids_item_that_takes_focus_is_held_with_its_line()
    {
        var items = Items(1000);
        using var r = TestRenderer.Render(new VirtualGrid<Item>
        {
            Items = () => items,
            Key = i => i.Id,
            Columns = 4,
            EstimatedLineSize = 100,
            Overscan = 0,
        });
        var scroller = r.Find("[data-virtual-list]");
        r.SetRect(scroller, new Rect(0, 0, 400, 500));
        r.Scroll(scroller, 0, 1000);
        r.Focus(Article(r, 47));

        // From the end of line 11 to the start of line 12; then line 11 grows.
        Press(r, "PageDown");
        Assert.Equal("48", FocusedIndex(r));
        r.SetRect(Article(r, 44).Parent!.Parent!, new Rect(0, 100, 400, 250));

        Assert.Equal(1150, scroller.ScrollTop);
    }

    [Fact]
    public void A_masonrys_tile_that_takes_focus_is_held_and_one_not_wholly_in_view_goes_to_the_start()
    {
        var items = Items(1000);
        using var r = TestRenderer.Render(new VirtualMasonry<Item>
        {
            Items = () => items,
            Key = i => i.Id,
            Lanes = 3,
            InitialWidth = 600,
            InitialViewport = 500,
            DefaultSize = 100,
            Overscan = 0,
        });
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 600, 500));
        r.Scroll(board, 0, 1050);
        r.Focus(Article(r, 40));

        Press(r, "PageDown");
        Assert.Equal("41", FocusedIndex(r));
        Assert.Equal(1050, board.ScrollTop);

        r.Focus(Article(r, 44));
        Press(r, "PageDown");
        Assert.Equal("45", FocusedIndex(r));
        Assert.Equal(1500, board.ScrollTop);
    }

    [Fact]
    public void A_table_has_no_feed_keys()
    {
        var items = Items(100);
        using var r = TestRenderer.Render(List(items, l =>
        {
            l.Layout = VirtualLayout.Table;
            l.Row = new Slot<Item>(i => Td(i.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }));
        var row = r.Find("tr[data-index=\"0\"]");
        r.Focus(row);

        r.KeyDown(row, "PageDown");

        Assert.Equal("tr", r.Focused?.Tag);
        Assert.Equal("0", FocusedIndex(r));
    }
}
