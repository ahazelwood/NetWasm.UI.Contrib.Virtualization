using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>A list that scrolls with the page, with other content above it; and a header inside a list's scroller.</summary>
public class PageModeTests
{
    public sealed record Item(int Id);

    private const double ListTop = 300;
    private const double Window = 600;

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static (TestRenderer R, TestElement List, VirtualList<Item> Virtual) RenderInPage(Signal<IReadOnlyList<Item>> items)
    {
        var list = new VirtualList<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 200,
            ScrollsWithPage = true,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        var r = TestRenderer.Render(list);
        var element = r.Find("[data-virtual-list]");
        r.SetRect(element, new Rect(0, ListTop, 400, 100_000));
        return (r, element, list);
    }

    // The page scrolled to pageTop, with the list ListTop (+ shift) from the page's top: as the browser lays it out.
    private static void ScrollPage(TestRenderer r, TestElement list, double pageTop, double shift = 0)
    {
        r.SetRect(list, new Rect(0, ListTop + shift - pageTop, 400, 100_000));
        r.ScrollWindow(0, pageTop, Window);
    }

    private static TestElement Row(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    [Fact]
    public void The_window_follows_the_page_scroll_with_content_above_the_list()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, element, list) = RenderInPage(items);
        using var renderer = r;

        // The page at its top: the list starts 300px down, so 300px of it is in view, plus overscan.
        ScrollPage(r, element, 0);
        Assert.Equal(0, list.Window.First);
        Assert.Equal(5, list.Window.Last);

        // 10,000px into the list.
        ScrollPage(r, element, ListTop + 10_000);
        Assert.Equal(98, list.Window.First);
        Assert.Equal(108, list.Window.Last);
        Assert.False(list.IsAtStart);
    }

    [Fact]
    public void The_list_has_no_scroller_of_its_own()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(10));
        var (r, element, _) = RenderInPage(items);
        using var renderer = r;

        Assert.DoesNotContain("overflow-y", element.GetAttribute("style") ?? string.Empty);
    }

    [Fact]
    public void A_row_above_the_view_growing_scrolls_the_page_by_as_much()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, element, _) = RenderInPage(items);
        using var renderer = r;
        ScrollPage(r, element, ListTop + 10_000);

        r.SetRect(Row(r, 99), new Rect(0, -100, 400, 250));

        Assert.Equal(ListTop + 10_150, r.WindowScrollTop);
    }

    [Fact]
    public void ScrollToIndex_scrolls_the_page_to_the_item()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, element, list) = RenderInPage(items);
        using var renderer = r;
        ScrollPage(r, element, 0);

        list.ScrollToIndex(500);

        Assert.Equal(ListTop + 50_000, r.WindowScrollTop);
        Assert.Contains(500, Enumerable.Range(list.Window.First, list.Window.Count));
    }

    [Fact]
    public void Content_above_the_list_changing_size_is_read_on_the_next_scroll()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, element, list) = RenderInPage(items);
        using var renderer = r;
        ScrollPage(r, element, ListTop + 10_000);

        // A banner of 2000px opened above the list: at the same page position the view is now 2000px higher in the list.
        // Moving doesn't resize the list, so no observation says so; the next scroll reads where the list is.
        ScrollPage(r, element, ListTop + 10_000, shift: 2000);

        Assert.Equal(78, list.Window.First);
    }

    [Fact]
    public void End_mode_in_the_page_follows_new_items()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var list = new VirtualList<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            ScrollsWithPage = true,
            AnchorMode = VirtualAnchorMode.End,
        };
        using var r = TestRenderer.Render(list);
        var element = r.Find("[data-virtual-list]");
        ScrollPage(r, element, ListTop + 10_000 - Window);

        items.Value = [.. items.Value, .. Items(2, firstId: 100)];

        Assert.Equal(ListTop + 10_200 - Window, r.WindowScrollTop);
    }

    [Theory]
    [InlineData(120, ListTop - 120)]
    [InlineData(400, 0)]
    public void Going_to_the_start_in_the_page_shows_it_below_what_covers_the_top_of_the_window(double covered, double expected)
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 100));
        var (r, element, list) = RenderInPage(items);
        using var renderer = r;
        list.ScrollPaddingStart = covered;
        ScrollPage(r, element, 5000);

        list.AnchorMode = VirtualAnchorMode.Start;
        list.ScrollToIndex(0);
        Assert.Equal(expected, r.WindowScrollTop);
        Assert.True(list.IsAtStart);

        // Held there: new items at the top come into view.
        items.Value = [.. Items(5), .. items.Value];
        Assert.Equal(expected, r.WindowScrollTop);
        Assert.Equal("item 0", Row(r, 0).Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    public void Going_to_an_item_near_the_start_in_the_page_shows_it_below_what_covers_the_top_of_the_window(int index)
    {
        var (r, element, list) = RenderInPage(new Signal<IReadOnlyList<Item>>(Items(1000)));
        using var renderer = r;
        list.ScrollPaddingStart = 180;
        ScrollPage(r, element, 5000);

        list.ScrollToIndex(index);

        Assert.Equal(ListTop + (index * 100) - 180, r.WindowScrollTop);
    }

    [Fact]
    public void The_user_scrolling_anywhere_on_the_page_ends_a_held_alignment()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, element, list) = RenderInPage(items);
        using var renderer = r;
        ScrollPage(r, element, 0);
        list.ScrollToIndex(500, ScrollAlign.End);

        r.DispatchWindow(new DomEvent("wheel"));
        ScrollPage(r, element, ListTop + 20_000);
        r.SetRect(Row(r, 201), new Rect(0, 0, 400, 400));

        // Row 201 is below the top of the view (row 200): it grows downwards, and nothing realigns to row 500.
        Assert.Equal(ListTop + 20_000, r.WindowScrollTop);
    }

    [Fact]
    public async Task A_page_list_renders_its_first_window_on_the_server()
    {
        var result = await NetWasm.UI.Server.ServerRenderer.RenderAsync(() => new VirtualList<Item>
        {
            Items = () => Items(1000),
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 0,
            InitialViewport = 500,
            ScrollsWithPage = true,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        }).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(result.Rendered);
        Assert.Equal(6, System.Text.RegularExpressions.Regex.Matches(result.Html, "<article").Count);
    }

        [Fact]
    public void A_header_in_the_scroller_moves_where_the_rows_start()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var list = new VirtualList<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 0,
            Header = new Slot(() => H2("Today")),
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.SetRect(r.Find("[data-header]"), new Rect(0, 0, 400, 50));

        // At the top the header shows, and nothing moved to hide it.
        Assert.Equal(0, feed.ScrollTop);
        Assert.True(list.IsAtStart);

        // 5050px down the scroller is 5000px into the rows.
        r.Scroll(feed, 0, 5050);
        Assert.Equal(50, list.Window.First);

        list.ScrollToIndex(10);
        Assert.Equal(1050, feed.ScrollTop);

        // The header grows by 30 while the view is below it: the view moves with the content.
        r.SetRect(r.Find("[data-header]"), new Rect(0, 0, 400, 80));
        Assert.Equal(1080, feed.ScrollTop);
        Assert.Equal(10, list.Window.First);

        // Back to the first item: the very top, header and all.
        list.ScrollToIndex(0);
        Assert.Equal(0, feed.ScrollTop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void At_the_top_of_the_page_a_change_to_the_list_leaves_the_content_above_it_in_view(bool prepend)
    {
        // Found in the demo: the list held its view no higher than its own top, so a change while the content above
        // it was in view scrolled that content away.
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 100));
        var (r, element, _) = RenderInPage(items);
        using var renderer = r;
        ScrollPage(r, element, 0);

        items.Value = prepend ? [.. Items(5), .. items.Value] : [.. items.Value, .. Items(5, firstId: 5000)];

        // The first item read stays where it was: below the 300px above the list, or pushed down by what came before.
        Assert.Equal(prepend ? 5 * 100 : 0, r.WindowScrollTop);
    }

    [Fact]
    public void Rows_added_between_the_view_top_and_the_item_read_move_the_view_as_they_settle()
    {
        // Found in the demo: at the top of the page the item read is below the content above the list. Rows prepended
        // fill the view above it, and as they were measured they grew downwards, pushing the item read away.
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 100));
        var (r, element, _) = RenderInPage(items);
        using var renderer = r;
        ScrollPage(r, element, 0);
        var read = r.Find("article[data-index=\"0\"]");

        items.Value = [.. Items(5), .. items.Value];
        const double prepended = 5 * 100;
        Assert.Equal(prepended, r.WindowScrollTop);

        // Row 3 of the new ones is in view, above the item read, and turns out 50px taller: the view follows.
        r.SetRect(r.Find("article[data-index=\"3\"]"), new Rect(0, 0, 400, 150));
        Assert.Equal(prepended + 50, r.WindowScrollTop);
        Assert.True(read.IsConnected);
    }
}
