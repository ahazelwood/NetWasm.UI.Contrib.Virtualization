using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>
/// The item a list change keeps still is held only while it is in view, and a saved place in keyed pages is found again
/// though its page isn't loaded yet.
/// </summary>
public class HoldAndRestoreTests
{
    public sealed record Item(int Id);

    private const double RowSize = 100;

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static TestElement Row(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    // A list scrolled to item 500, then 10 items added above it: that item is held at the top of the view.
    private static (TestRenderer R, TestElement Feed, VirtualList<Item> List) ListHoldingAnItem()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 1000));
        var list = new VirtualList<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            EstimatedSize = _ => RowSize,
            Overscan = 200,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 50_000);
        items.Value = [.. Items(10), .. items.Value];
        Assert.Equal(51_000, feed.ScrollTop);
        return (r, feed, list);
    }

    // Scroll events with no wheel, touch, key or pointer event before them: a fling still running when the list
    // changed, find-in-page, or a screen reader moving the view.
    [Fact]
    public void An_item_scrolled_out_of_view_without_an_input_event_is_held_no_longer_going_down()
    {
        var (r, feed, _) = ListHoldingAnItem();
        using var renderer = r;

        r.Scroll(feed, 0, 60_000);
        r.SetRect(Row(r, 598), new Rect(0, -200, 400, RowSize + 300));

        // The row above the view grew: what is on screen now stays, though the item once held is far above that row.
        Assert.Equal(60_300, feed.ScrollTop);
    }

    [Fact]
    public void An_item_scrolled_out_of_view_without_an_input_event_is_held_no_longer_going_up()
    {
        var (r, feed, _) = ListHoldingAnItem();
        using var renderer = r;

        r.Scroll(feed, 0, 40_000);
        r.SetRect(Row(r, 402), new Rect(0, 200, 400, RowSize + 300));

        // A row in view grows downwards; the item once held, below it, doesn't pull the view along.
        Assert.Equal(40_000, feed.ScrollTop);
    }

    [Fact]
    public void An_item_still_in_view_after_a_small_scroll_stays_held()
    {
        var (r, feed, _) = ListHoldingAnItem();
        using var renderer = r;

        // Item 1500 (row 510) is now 150px down the view, with row 509 in view above it.
        r.Scroll(feed, 0, 50_850);
        r.SetRect(Row(r, 509), new Rect(0, 50, 400, RowSize + 40));

        Assert.Equal(50_890, feed.ScrollTop);
    }

    [Theory]
    [InlineData(6000)]
    [InlineData(1000)]
    public void Masonry_holds_an_item_only_while_it_is_in_view(double scrolledTo)
    {
        const double laneWidth = 200, grown = 50;
        var items = new Signal<IReadOnlyList<Item>>(Items(300, firstId: 1000));
        var masonry = new VirtualMasonry<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            Lanes = 3,
            InitialWidth = 3 * laneWidth,
            DefaultSize = RowSize,
            Overscan = 0,
        };
        using var r = TestRenderer.Render(masonry);
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 3 * laneWidth, 500));
        r.Scroll(board, 0, 3000);
        items.Value = [.. Items(3), .. items.Value];
        Assert.Equal(3100, board.ScrollTop);

        // The view moves on without an input event, then a tile just above it settles taller.
        r.Scroll(board, 0, scrolledTo);
        var first = (int)(scrolledTo / RowSize) * 3;
        r.SetRect(Row(r, first - 3), new Rect(0, -RowSize, laneWidth, RowSize + grown));

        // The tile at the view's top is still there, and so are its neighbours in the other lanes.
        Assert.Equal((0, board.ScrollTop), masonry.PlaceOf(first));
        Assert.Equal((1, board.ScrollTop), masonry.PlaceOf(first + 1));
        Assert.Equal((2, board.ScrollTop), masonry.PlaceOf(first + 2));
        Assert.InRange(board.ScrollTop, scrolledTo + 1, scrolledTo + grown);
    }

    private const int PageSize = 50;

    private static VirtualList<Item> Keyed(ItemsProvider<Item> provider, VirtualListState? state) => new()
    {
        ItemsProvider = provider,
        Key = i => i.Id,
        PageSize = PageSize,
        DefaultSize = RowSize,
        Overscan = 0,
        InitialState = state,
        Row = new Slot<Item>(i => Span("item " + i.Id)),
    };

    private static ItemsProvider<Item> From(List<Item> server) => (start, count, _) =>
        Task.FromResult(new ItemsPage<Item>(server.Skip(start).Take(count).ToList(), server.Count));

    private static VirtualListState StateAt(List<Item> server, double top)
    {
        var list = Keyed(From(server), null);
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, top);
        return list.GetState();
    }

    [Fact]
    public void A_saved_place_in_keyed_pages_loads_its_page_and_comes_back()
    {
        var server = Items(500);
        var state = StateAt(server, 12_010);
        Assert.Equal(120, state.TopKey);

        using var r = TestRenderer.Render(Keyed(From(server), state));

        Assert.Equal(12_010, r.Find("[data-virtual-list]").ScrollTop);
        Assert.Equal("item 120", Row(r, 120).Text);
    }

    [Fact]
    public void A_saved_place_in_keyed_pages_follows_its_item_when_the_server_added_some_before_it()
    {
        var server = Items(500);
        var state = StateAt(server, 12_010);
        server.InsertRange(0, Items(3, firstId: 9000));

        using var r = TestRenderer.Render(Keyed(From(server), state));

        Assert.Equal(12_310, r.Find("[data-virtual-list]").ScrollTop);
        Assert.Equal("item 120", Row(r, 123).Text);
    }

    [Fact]
    public void A_refresh_after_a_jump_follows_the_item_and_not_the_index_jumped_to()
    {
        var server = Items(500);
        var list = Keyed(From(server), null);
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        list.ScrollToIndex(200);
        var before = feed.ScrollTop;

        server.InsertRange(0, Items(5, firstId: 9000));
        list.Refresh();
        Assert.Equal("item 200", Row(r, 205).Text);
        Assert.Equal(before + 500, feed.ScrollTop);

        // Rows report their sizes after that, which is when a jump still held on would line up again.
        r.SetRect(Row(r, 206), new Rect(0, 0, 400, 90));
        Assert.Equal(before + 500, feed.ScrollTop);
    }

    [Fact]
    public void A_saved_place_whose_item_left_the_server_comes_back_at_the_same_index()
    {
        var server = Items(500);
        var state = StateAt(server, 12_010);
        server.RemoveAt(120);
        using var r = TestRenderer.Render(Keyed(From(server), state));
        var feed = r.Find("[data-virtual-list]");
        Assert.Equal(12_010, feed.ScrollTop);

        // Given up for good: pages that load later don't move the view.
        r.Scroll(feed, 0, 30_000);
        Assert.Equal(30_000, feed.ScrollTop);
        Assert.Equal("item 301", Row(r, 300).Text);
    }

    [Fact]
    public void A_saved_place_past_the_end_of_a_shorter_list_comes_back_at_its_end()
    {
        var state = StateAt(Items(500), 45_010);

        using var r = TestRenderer.Render(Keyed(From(Items(60)), state));

        Assert.Equal("item 59", Row(r, 59).Text);
    }

    [Fact]
    public void The_user_scrolling_while_a_saved_place_loads_keeps_the_view_where_they_took_it()
    {
        using var inline = new Late();
        var server = Items(500);
        var state = StateAt(server, 12_010);
        var saved = new TaskCompletionSource<ItemsPage<Item>>();
        ItemsProvider<Item> provider = (start, count, ct) => start == 2 * PageSize ? saved.Task : From(server)(start, count, ct);
        using var r = TestRenderer.Render(Keyed(provider, state));
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        r.Dispatch(feed, new DomEvent("wheel"));
        r.Scroll(feed, 0, 200);
        saved.SetResult(new ItemsPage<Item>(server.GetRange(2 * PageSize, PageSize), server.Count));

        Assert.Equal(200, feed.ScrollTop);
    }

    [Fact]
    public void A_saved_place_waits_for_the_first_page()
    {
        using var inline = new Late();
        var server = Items(500);
        var state = StateAt(server, 12_010);
        var first = new TaskCompletionSource<ItemsPage<Item>>();
        ItemsProvider<Item> provider = (start, count, ct) => start == 0 ? first.Task : From(server)(start, count, ct);
        using var r = TestRenderer.Render(Keyed(provider, state));
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        first.SetResult(new ItemsPage<Item>(server.GetRange(0, PageSize), server.Count));

        Assert.Equal(12_010, feed.ScrollTop);
        Assert.Equal("item 120", Row(r, 120).Text);
    }
}

/// <summary>
/// For tests that end a task a component awaits: until disposed there is no synchronization context, so what follows
/// the await runs inside SetResult and a test needs no waiting. It has to be in place before the await starts, which is
/// when the context is captured.
/// </summary>
internal sealed class Late : IDisposable
{
    private readonly SynchronizationContext? context = SynchronizationContext.Current;

    public Late() => SynchronizationContext.SetSynchronizationContext(null);

    public void Dispose() => SynchronizationContext.SetSynchronizationContext(context);
}
