using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>Paged data from a server that answers late, fails, or changed between two pages.</summary>
public class PagedFaultTests
{
    private const int PageSize = 50;

    public sealed record Item(int Id);

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static ItemsPage<Item> Page(List<Item> server, int start) =>
        new(server.GetRange(start, Math.Min(PageSize, server.Count - start)), server.Count);

    private static VirtualList<Item> List(ItemsProvider<Item> provider, bool keyed = true) => new()
    {
        ItemsProvider = provider,
        Key = keyed ? i => i.Id : null,
        PageSize = PageSize,
        MaxAttempts = 1,
        DefaultSize = 100,
        Overscan = 0,
        InitialViewport = 500,
        Row = new Slot<Item>(i => P("item " + i.Id)),
        Placeholder = new Slot<int>(i => Span("row " + i)),
    };

    private static TestElement Scroller(TestRenderer r) => r.Find("[data-virtual-list]");

    private static string Row(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]").Text;

    [Fact]
    public void An_answer_from_before_Refresh_that_comes_after_the_new_one_is_ignored()
    {
        using var inline = new Late();
        var loads = new List<TaskCompletionSource<ItemsPage<Item>>>();

        // A provider that doesn't look at its token.
        var list = List((_, _, _) => { loads.Add(new()); return loads[^1].Task; });
        using var r = TestRenderer.Render(list);
        list.Refresh();
        Assert.Equal(2, loads.Count);

        loads[1].SetResult(Page(Items(100, firstId: 500), 0));
        loads[0].SetResult(Page(Items(1000), 0));

        Assert.Equal("item 500", Row(r, 0));
        Assert.Equal("100", r.Find("article").GetAttribute("aria-setsize"));
    }

    [Fact]
    public void An_answer_that_comes_after_the_list_went_does_nothing()
    {
        using var inline = new Late();
        var server = Items(1000);
        var requests = 0;
        var ranges = 0;
        var late = new TaskCompletionSource<ItemsPage<Item>>();
        var list = List((_, _, _) => { requests++; return late.Task; });
        list.InitialItemIndex = 500;
        list.OnRangeChanged = _ => ranges++;
        var r = TestRenderer.Render(list);
        var before = ranges;
        r.Dispose();

        late.SetResult(Page(server, 0));
        list.Refresh();

        Assert.Equal((1, before), (requests, ranges));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Refresh_starts_over_after_the_first_page_failed_or_the_list_was_empty(bool failed)
    {
        var server = new List<Item>();
        var list = List((start, _, _) => failed ? throw new IOException("offline") : Task.FromResult(Page(server, start)));
        using var r = TestRenderer.Render(list);
        Assert.Empty(r.FindAll("article"));

        failed = false;
        server.AddRange(Items(200));
        list.Refresh();

        Assert.Equal("item 0", Row(r, 0));
        Assert.Equal("200", r.Find("article").GetAttribute("aria-setsize"));
    }

    [Fact]
    public void An_item_in_two_pages_is_shown_once_by_its_key_and_its_old_place_by_its_index()
    {
        var server = Items(1000);
        var list = List((start, _, _) => Task.FromResult(Page(server, start)));
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        // A new item at the top moves the last one of page 0 to page 1, which loads after that.
        server.Insert(0, new Item(5000));
        server.RemoveAt(1000);
        r.Scroll(feed, 0, 4800);

        Assert.Equal("item 49", Row(r, 49));
        Assert.Equal("item 49", Row(r, 50));
        Assert.Equal("item 50", Row(r, 51));
        Assert.Equal(["48", "49", "50", "51", "52"], r.FindAll("article").Take(5).Select(a => a.GetAttribute("data-index")));

        // The key means the place in the page that came last.
        Assert.True(list.ScrollToKey(49));
        Assert.Equal(5000, feed.ScrollTop);
    }

    [Fact]
    public void A_jump_target_past_the_end_of_a_list_that_got_shorter_is_let_go()
    {
        var server = Items(1000);
        var list = List((start, _, _) => Task.FromResult(Page(server, Math.Min(start, server.Count))));
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        list.ScrollToIndex(948);
        Assert.Equal("item 948", Row(r, 948));

        // The page above says there are only 500 left. The key of item 948 still has the place it was loaded at.
        server.RemoveRange(500, 500);
        list.ScrollToIndex(899);
        Assert.Equal("500", r.Find("article").GetAttribute("aria-setsize"));
        Assert.False(list.ScrollToKey(948));

        var last = r.FindAll("article")[^1];
        r.SetRect(last, new Rect(0, 0, 400, 150));
        Assert.True(feed.ScrollTop <= 50_050 - 500);
    }

    [Fact]
    public void Pages_passed_by_are_cancelled_and_asked_for_again_when_they_come_back()
    {
        using var inline = new Late();
        var server = Items(10_000);
        var requests = new List<(int Start, CancellationToken Token, TaskCompletionSource<ItemsPage<Item>> Answer)>();
        var list = List((start, _, ct) =>
        {
            if (start == 0) { return Task.FromResult(Page(server, 0)); }
            requests.Add((start, ct, new()));
            return requests[^1].Answer.Task;
        });
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        r.Scroll(feed, 0, 101_000);
        r.Scroll(feed, 0, 501_000);
        r.Scroll(feed, 0, 901_000);

        Assert.Equal([1000, 5000, 9000], requests.Select(q => q.Start));
        Assert.Equal([true, true, false], requests.Select(q => q.Token.IsCancellationRequested));
        Assert.Equal("true", r.Find("[role=feed]").GetAttribute("aria-busy"));

        requests[2].Answer.SetResult(Page(server, 9000));
        Assert.Equal("item 9010", Row(r, 9010));
        Assert.Equal("false", r.Find("[role=feed]").GetAttribute("aria-busy"));

        // What a cancelled page brings after all isn't taken in; back in view it is asked for anew.
        requests[0].Answer.SetResult(Page(server, 1000));
        r.Scroll(feed, 0, 101_000);
        Assert.Equal("row 1010", Row(r, 1010));
        Assert.Equal([1000, 5000, 9000, 1000], requests.Select(q => q.Start));
        requests[3].Answer.SetResult(Page(server, 1000));
        Assert.Equal("item 1010", Row(r, 1010));
    }

    [Fact]
    public void Settings_far_out_of_range_still_show_items()
    {
        var items = Items(30);
        var list = new VirtualList<Item> { Items = () => items, OverscanCount = int.MaxValue, Row = new Slot<Item>(i => P("item " + i.Id)) };
        using (var r = TestRenderer.Render(list))
        {
            Assert.Equal(30, r.FindAll("article").Count);
        }

        var grid = new VirtualGrid<Item> { Items = () => items, Columns = int.MaxValue, Cell = new Slot<Item>(i => P("item " + i.Id)) };
        using (var r = TestRenderer.Render(grid))
        {
            Assert.Equal(30, r.FindAll("article").Count);
        }

        // A negative gap that takes away all of the least width: lanes of a pixel at most, not without number.
        var masonry = new VirtualMasonry<Item> { Items = () => items, Gap = -20, MinLaneWidth = 20, Item = new Slot<Item>(i => P("item " + i.Id)) };
        using (var r = TestRenderer.Render(masonry))
        {
            Assert.InRange(masonry.LaneCount, 1, 2000);
        }

        var narrow = new VirtualGrid<Item> { Items = () => items, Gap = -20, MinColumnWidth = 20, Cell = new Slot<Item>(i => P("item " + i.Id)) };
        using (var r = TestRenderer.Render(narrow))
        {
            Assert.InRange(narrow.ColumnCount, 1, 2000);
        }
    }
}
