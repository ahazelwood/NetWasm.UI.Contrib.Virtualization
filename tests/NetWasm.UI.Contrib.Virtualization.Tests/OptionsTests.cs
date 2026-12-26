using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>The options Blazor's Virtualize has, and the slots and callbacks other virtual lists offer.</summary>
public class OptionsTests
{
    public sealed record Item(int Id);

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static VirtualList<Item> List(Func<IReadOnlyList<Item>> items) => new()
    {
        Items = items,
        Key = i => i.Id,
        EstimatedSize = _ => 100,
        Overscan = 200,
        Row = new Slot<Item>(i => Span("item " + i.Id)),
    };

    private static int[] Indexes(TestRenderer r) =>
        r.FindAll("[data-index]").Select(a => int.Parse(a.GetAttribute("data-index")!)).ToArray();

    [Fact]
    public void OverscanCount_adds_items_on_each_side_of_the_pixel_window()
    {
        var items = Items(1000);
        var list = List(() => items);
        list.OverscanCount = 3;
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        r.Scroll(feed, 0, 50_000);

        Assert.Equal(Enumerable.Range(495, 16), Indexes(r));
    }

    [Fact]
    public void MaxItemCount_keeps_the_rows_from_the_view_down()
    {
        var items = Items(1000);
        var list = List(() => items);
        list.MaxItemCount = 4;
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");

        r.Scroll(feed, 0, 50_000);

        Assert.Equal(Enumerable.Range(500, 4), Indexes(r));
        Assert.Equal(50_000, double.Parse(r.Find("[data-spacer=top]").GetAttribute("style")!["height:".Length..^2]));
    }

    [Fact]
    public void EmptyContent_shows_while_there_are_no_items()
    {
        var items = new Signal<IReadOnlyList<Item>>(Array.Empty<Item>());
        var list = List(() => items.Value);
        list.EmptyContent = new Slot(() => P(Class("none"), "Nothing yet"));
        using var r = TestRenderer.Render(list);

        Assert.Equal("Nothing yet", r.Find(".none").Text);

        items.Value = Items(2);
        Assert.Empty(r.FindAll(".none"));
        Assert.Equal(2, r.FindAll("article").Count);
    }

    [Fact]
    public void InitialItemIndex_scrolls_to_the_item_once_mounted()
    {
        var items = Items(1000);
        var list = List(() => items);
        list.InitialItemIndex = 300;
        using var r = TestRenderer.Render(list);

        Assert.Equal(30_000, r.Find("[data-virtual-list]").ScrollTop);
        Assert.Contains(300, Indexes(r));
    }

    [Fact]
    public void InitialItemIndex_waits_for_the_first_page_of_an_ItemsProvider()
    {
        ItemsProvider<Item> provider = (start, count, _) =>
            Task.FromResult(new ItemsPage<Item>(Items(Math.Min(count, 500 - start), start), 500));
        using var r = TestRenderer.Render(new VirtualList<Item>
        {
            ItemsProvider = provider,
            DefaultSize = 50,
            InitialItemIndex = 200,
            Row = new Slot<Item>(i => Span("item " + i.Id)),
        });

        Assert.Equal(10_000, r.Find("[data-virtual-list]").ScrollTop);
        Assert.Equal("item 200", r.Find("[data-index=\"200\"]").Text);
    }

    [Fact]
    public void Refresh_reads_a_list_changed_in_place()
    {
        var items = Items(3);
        VirtualList<Item>? list = null;
        using var r = TestRenderer.Render(new Host(() =>
        {
            list = List(() => items);
            return Div(Button(OnClick(() => { items.Add(new Item(3)); list.Refresh(); })), list);
        }));

        r.Click(r.Find("button"));

        Assert.Equal(4, r.FindAll("article").Count);
        Assert.Equal(4, list!.Count);
    }

    [Fact]
    public void Refresh_of_pages_with_a_key_follows_the_item_in_view_when_items_were_added_before_it()
    {
        // The server's list: 1000 items; later 30 more come in at the top.
        var server = Items(1000, firstId: 1000);
        var requests = new List<int>();
        ItemsProvider<Item> provider = (start, count, _) =>
        {
            requests.Add(start);
            return Task.FromResult(new ItemsPage<Item>(server.Skip(start).Take(count).ToList(), server.Count));
        };
        VirtualList<Item>? list = null;
        using var r = TestRenderer.Render(new Host(() =>
        {
            list = new VirtualList<Item>
            {
                ItemsProvider = provider,
                Key = i => i.Id,
                PageSize = 20,
                DefaultSize = 100,
                Overscan = 0,
                Row = new Slot<Item>(i => Span("item " + i.Id)),
            };
            return Div(Button(OnClick(() => list.Refresh())), list);
        }));
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 300));
        r.Scroll(feed, 0, 50_050);
        Assert.Equal("item 1500", r.Find("[data-index=\"500\"]").Text);

        server.InsertRange(0, Items(30, firstId: 0));
        requests.Clear();
        r.Click(r.Find("button"));

        // The pages around the old view came first, then the page 30 items further on, where the item now is.
        Assert.Equal(53_050, feed.ScrollTop);
        Assert.Equal("item 1500", r.Find("[data-index=\"530\"]").Text);
        Assert.True(requests.Count <= 3, string.Join(",", requests));
    }

    [Fact]
    public void Table_layout_renders_rows_in_a_tbody_with_a_header_and_row_indexes()
    {
        var items = Items(1000);
        var list = List(() => items);
        list.Layout = VirtualLayout.Table;
        list.Row = new Slot<Item>(i => El("td", "item " + i.Id));
        list.TableHeader = new Slot(() => El("tr", El("th", "Name")));
        using var r = TestRenderer.Render(list);

        var table = r.Find("[data-virtual-list] table");
        Assert.Equal("1001", table.GetAttribute("aria-rowcount"));
        Assert.Equal("Name", r.Find("thead th").Text);
        Assert.Equal(2, r.FindAll("tbody tr[data-spacer]").Count);
        var first = r.Find("tbody tr[data-index=\"0\"]");
        Assert.Equal("2", first.GetAttribute("aria-rowindex"));
        Assert.Null(first.GetAttribute("aria-posinset"));
        Assert.Empty(r.FindAll("[role=feed]"));
        Assert.Empty(r.FindAll("article"));

        // Its rows don't take focus, so the scroller does, for the keyboard to scroll it.
        Assert.Equal("0", r.Find("[data-virtual-list]").GetAttribute("tabindex"));
        Assert.Null(r.Find("[data-virtual-list]").GetAttribute("role"));
    }

    [Fact]
    public void The_end_of_a_table_is_below_its_header_row()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var list = List(() => items.Value);
        list.Layout = VirtualLayout.Table;
        list.AnchorMode = VirtualAnchorMode.End;
        list.EstimatedSize = _ => 100;
        list.Row = new Slot<Item>(i => El("td", "item " + i.Id));
        list.TableHeader = new Slot(() => El("tr", El("th", "Name")));
        using var r = TestRenderer.Render(list);
        var scroller = r.Find("[data-virtual-list]");
        r.SetRect(scroller, new Rect(0, 0, 400, 500));
        r.SetRect(r.Find("thead"), new Rect(0, 0, 400, 30));

        list.ScrollToIndex(99, ScrollAlign.End);
        Assert.Equal(10_000 + 30 - 500, scroller.ScrollTop);

        items.Value = Items(110);
        Assert.Equal(11_000 + 30 - 500, scroller.ScrollTop);

        // An item before the end, at the bottom of the view: its rows start below the header too.
        list.ScrollToIndex(49, ScrollAlign.End);
        Assert.Equal(5000 + 30 - 500, scroller.ScrollTop);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Corrections_of_less_than_a_pixel_add_up_however_the_browser_rounds_them(bool stillScrolling)
    {
        var items = Items(1000);
        var list = List(() => items);
        list.EstimatedSize = _ => 100;
        list.Overscan = 300;
        using var r = TestRenderer.Render(list);
        var scroller = r.Find("[data-virtual-list]");
        r.SetRect(scroller, new Rect(0, 0, 400, 500));
        r.Scroll(scroller, 0, 5000);
        if (!stillScrolling)
        {
            r.AdvanceTime(1000);
        }

        // Rows above the view, each 0.4px taller than estimated. A browser rounds the position it is sent to, and says
        // so in a scroll event when that moved it.
        for (var i = 47; i < 50; i++)
        {
            var before = Math.Round(scroller.ScrollTop);
            r.SetRect(r.Find($"[data-index=\"{i}\"]"), new Rect(0, 0, 400, 100.4));
            if (Math.Round(scroller.ScrollTop) != before)
            {
                r.Scroll(scroller, 0, Math.Round(scroller.ScrollTop));
            }
        }

        // 1.2px in all; rounded one by one they would come to nothing.
        Assert.Equal(5001, Math.Round(scroller.ScrollTop));
    }

    [Theory]
    [InlineData(false, "0")]
    [InlineData(true, null)]
    public void A_named_table_is_a_region_that_takes_focus_when_it_scrolls_itself(bool scrollsWithPage, string? tabindex)
    {
        var items = Items(100);
        var list = List(() => items);
        list.Layout = VirtualLayout.Table;
        list.Label = "People";
        list.ScrollsWithPage = scrollsWithPage;
        list.Row = new Slot<Item>(i => El("td", "item " + i.Id));
        using var r = TestRenderer.Render(list);

        var scroller = r.Find("[data-virtual-list]");
        Assert.Equal("region", scroller.GetAttribute("role"));
        Assert.Equal("People", scroller.GetAttribute("aria-label"));
        Assert.Equal("false", scroller.GetAttribute("aria-busy"));
        Assert.Equal(tabindex, scroller.GetAttribute("tabindex"));
    }

    [Fact]
    public void Only_the_rows_are_in_the_feed()
    {
        var items = Items(100);
        var list = List(() => items);
        list.Header = new Slot(() => El("button", "Older"));
        list.Footer = new Slot(() => El("button", "Newer"));
        using var r = TestRenderer.Render(list);

        var feed = r.Find("[data-virtual-list] [role=feed]");
        Assert.Equal("display:contents", feed.GetAttribute("style"));
        Assert.All(feed.Children, c => Assert.True(c.GetAttribute("data-spacer") is not null || c.GetAttribute("data-index") is not null));
        Assert.Equal(2, r.FindAll("[data-virtual-list] button").Count);
    }

    [Fact]
    public void Spacer_and_item_tags_can_be_chosen()
    {
        var items = Items(10);
        var list = List(() => items);
        list.SpacerElement = "li";
        list.ItemElement = "li";
        using var r = TestRenderer.Render(list);

        Assert.Equal(2, r.FindAll("li[data-spacer]").Count);
        Assert.Equal(10, r.FindAll("li[data-index]").Count);
    }

    [Fact]
    public void Header_and_Footer_scroll_with_the_rows()
    {
        var items = Items(3);
        var list = List(() => items);
        list.Header = new Slot(() => H2("Today"));
        list.Footer = new Slot(() => P("That's all"));
        using var r = TestRenderer.Render(list);

        var html = r.Find("[data-virtual-list]").Html;
        Assert.True(html.IndexOf("Today", StringComparison.Ordinal) < html.IndexOf("item 0", StringComparison.Ordinal));
        Assert.True(html.IndexOf("item 2", StringComparison.Ordinal) < html.IndexOf("That's all", StringComparison.Ordinal));
    }

    [Fact]
    public void Range_and_edge_callbacks_report_changes_once()
    {
        var items = Items(1000);
        var ranges = new List<ItemRange>();
        var edges = new List<(bool, bool)>();
        var list = List(() => items);
        list.OnRangeChanged = ranges.Add;
        list.OnEdgesChanged = (start, end) => edges.Add((start, end));
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        ranges.Clear();

        r.Scroll(feed, 0, 50_000);
        r.Scroll(feed, 0, 50_001);
        r.Scroll(feed, 0, 99_500);

        Assert.Equal(new[] { new ItemRange(498, 507), new ItemRange(993, 999) }, ranges);
        Assert.Equal(new[] { (false, false), (false, true) }, edges);
    }

    private sealed class Host(Func<Node> build) : Component
    {
        protected override Node Build() => build();
    }

    // Two elements for BeforeFeed and AfterFeed, made where elements are made: in a render.
    private static (Element Before, Element After) Exits()
    {
        Element? before = null;
        Element? after = null;
        using (TestRenderer.Render(new Host(() => Div(before = Button("before"), after = Button("after")))))
        {
        }

        return (before!, after!);
    }

    [Fact]
    public void A_grid_reads_back_its_feed_options()
    {
        var (before, after) = Exits();
        var grid = new VirtualGrid<Item> { FeedKeys = false, BeforeFeed = before, AfterFeed = after };

        Assert.False(grid.FeedKeys);
        Assert.Same(before, grid.BeforeFeed);
        Assert.Same(after, grid.AfterFeed);
    }

    [Fact]
    public void Every_masonry_option_reads_back_what_was_set()
    {
        // The masonry keeps its options in a core shared by all item types: each one set is the one read back.
        Func<IReadOnlyList<Item>> items = () => [];
        Func<Item, object> key = i => i.Id;
        Func<Item, double> estimate = _ => 10;
        var item = new Slot<Item>(i => P("item"));
        Func<CancellationToken, Task> more = _ => Task.CompletedTask;
        Func<bool> hasMore = () => true;
        var (before, after) = Exits();

        var masonry = new VirtualMasonry<Item>
        {
            Items = items,
            Key = key,
            Lanes = 3,
            MinLaneWidth = 201,
            Gap = 5,
            EstimatedSize = estimate,
            DefaultSize = 202,
            Overscan = 203,
            InitialWidth = 204,
            InitialViewport = 205,
            Item = item,
            AnchorMode = VirtualAnchorMode.End,
            Label = "board",
            FeedKeys = false,
            BeforeFeed = before,
            AfterFeed = after,
            OnNearEnd = more,
            NearEndThreshold = 206,
            HasMore = hasMore,
            MaxAttempts = 4,
            RetryDelayMs = 207,
        };

        Assert.Same(items, masonry.Items);
        Assert.Same(key, masonry.Key);
        Assert.Equal(3, masonry.Lanes);
        Assert.Equal(201, masonry.MinLaneWidth);
        Assert.Equal(5, masonry.Gap);
        Assert.Same(estimate, masonry.EstimatedSize);
        Assert.Equal(202, masonry.DefaultSize);
        Assert.Equal(203, masonry.Overscan);
        Assert.Equal(204, masonry.InitialWidth);
        Assert.Equal(205, masonry.InitialViewport);
        Assert.Same(item, masonry.Item);
        Assert.Equal(VirtualAnchorMode.End, masonry.AnchorMode);
        Assert.Equal("board", masonry.Label);
        Assert.False(masonry.FeedKeys);
        Assert.Same(before, masonry.BeforeFeed);
        Assert.Same(after, masonry.AfterFeed);
        Assert.Same(more, masonry.OnNearEnd);
        Assert.Equal(206, masonry.NearEndThreshold);
        Assert.Same(hasMore, masonry.HasMore);
        Assert.Equal(4, masonry.MaxAttempts);
        Assert.Equal(207, masonry.RetryDelayMs);

        // Unset, the options that make parts of the core read back null, and the core holds none.
        masonry.Items = null;
        masonry.Item = null;
        Assert.Null(masonry.Items);
        Assert.Null(masonry.Item);
    }

    [Fact]
    public void Every_option_reads_back_what_was_set()
    {
        var (before, after) = Exits();
        // The list keeps its options in a core shared by all item types: each one set on the list is the one read back.
        Func<IReadOnlyList<Item>> items = () => [];
        ItemsProvider<Item> provider = (start, count, ct) => Task.FromResult(new ItemsPage<Item>([], 0));
        Func<Item, object> key = i => i.Id;
        Func<Item, double> estimate = _ => 10;
        Func<Item, bool> header = _ => false;
        var row = new Slot<Item>(i => P("item"));
        var seek = new Slot<int>(i => P("seek"));
        var placeholder = new Slot<int>(i => P("loading"));
        var empty = new Slot(() => P("none"));
        var error = new Slot<BoundedLoader>(l => P("failed"));
        var head = new Slot(() => P("head"));
        var foot = new Slot(() => P("foot"));
        var thead = new Slot(() => P("thead"));
        Func<CancellationToken, Task> more = _ => Task.CompletedTask;
        Func<bool> hasMore = () => true;
        Action<ItemRange> range = _ => { };
        Action<bool, bool> edges = (_, _) => { };
        var state = new VirtualList<Item> { Items = items }.GetState();

        var list = new VirtualList<Item>
        {
            Items = items,
            ItemsProvider = provider,
            PageSize = 7,
            Key = key,
            EstimatedSize = estimate,
            DefaultSize = 11,
            Overscan = 12,
            OverscanCount = 13,
            MaxItemCount = 14,
            InitialViewport = 15,
            InitialItemIndex = 16,
            AnchorMode = VirtualAnchorMode.End,
            ScrollsWithPage = true,
            Layout = VirtualLayout.Table,
            Orientation = VirtualOrientation.Horizontal,
            Gap = 17,
            ScrollPaddingStart = 18,
            ScrollPaddingEnd = 19,
            IsGroupHeader = header,
            StickyOffset = 20,
            ScrollSeekPlaceholder = seek,
            ScrollSeekVelocity = 21,
            ScrollIdleMs = 22,
            InitialState = state,
            SpacerElement = "li",
            ItemElement = "section",
            TableHeader = thead,
            Row = row,
            Placeholder = placeholder,
            EmptyContent = empty,
            LoadError = error,
            OnNearEnd = more,
            NearEndThreshold = 23,
            HasMore = hasMore,
            MaxAttempts = 24,
            RetryDelayMs = 25,
            Label = "label",
            FeedKeys = false,
            BeforeFeed = before,
            AfterFeed = after,
            Header = head,
            Footer = foot,
            OnRangeChanged = range,
            OnEdgesChanged = edges,
        };

        Assert.Same(items, list.Items);
        Assert.Same(provider, list.ItemsProvider);
        Assert.Equal(7, list.PageSize);
        Assert.Same(key, list.Key);
        Assert.Same(estimate, list.EstimatedSize);
        Assert.Equal(11, list.DefaultSize);
        Assert.Equal(12, list.Overscan);
        Assert.Equal(13, list.OverscanCount);
        Assert.Equal(14, list.MaxItemCount);
        Assert.Equal(15, list.InitialViewport);
        Assert.Equal(16, list.InitialItemIndex);
        Assert.Equal(VirtualAnchorMode.End, list.AnchorMode);
        Assert.True(list.ScrollsWithPage);
        Assert.Equal(VirtualLayout.Table, list.Layout);
        Assert.Equal(VirtualOrientation.Horizontal, list.Orientation);
        Assert.Equal(17, list.Gap);
        Assert.Equal(18, list.ScrollPaddingStart);
        Assert.Equal(19, list.ScrollPaddingEnd);
        Assert.Same(header, list.IsGroupHeader);
        Assert.Equal(20, list.StickyOffset);
        Assert.Same(seek, list.ScrollSeekPlaceholder);
        Assert.Equal(21, list.ScrollSeekVelocity);
        Assert.Equal(22, list.ScrollIdleMs);
        Assert.Same(state, list.InitialState);
        Assert.Equal("li", list.SpacerElement);
        Assert.Equal("section", list.ItemElement);
        Assert.Same(thead, list.TableHeader);
        Assert.Same(row, list.Row);
        Assert.Same(placeholder, list.Placeholder);
        Assert.Same(empty, list.EmptyContent);
        Assert.Same(error, list.LoadError);
        Assert.Same(more, list.OnNearEnd);
        Assert.Equal(23, list.NearEndThreshold);
        Assert.Same(hasMore, list.HasMore);
        Assert.Equal(24, list.MaxAttempts);
        Assert.Equal(25, list.RetryDelayMs);
        Assert.Equal("label", list.Label);
        Assert.False(list.FeedKeys);
        Assert.Same(before, list.BeforeFeed);
        Assert.Same(after, list.AfterFeed);
        Assert.Same(head, list.Header);
        Assert.Same(foot, list.Footer);
        Assert.Same(range, list.OnRangeChanged);
        Assert.Same(edges, list.OnEdgesChanged);

        // Unset, the options that make optional parts of the core read back null.
        list.Items = null;
        list.ItemsProvider = null;
        list.IsGroupHeader = null;
        list.Row = null;
        list.OnNearEnd = null;
        Assert.Null(list.Items);
        Assert.Null(list.ItemsProvider);
        Assert.Null(list.IsGroupHeader);
        Assert.Null(list.Row);
        Assert.Null(list.OnNearEnd);
    }

    [Fact]
    public void Rows_beyond_the_view_that_a_measurement_calls_for_are_added_just_after()
    {
        // A browser doesn't measure rows added while it measures, before it paints: a frame would show the view placed by
        // the estimates of the rows just added above it.
        var items = Items(1000);
        var list = List(() => items);
        list.EstimatedSize = _ => 100;
        list.Overscan = 300;
        using var r = TestRenderer.Render(list);
        var scroller = r.Find("[data-virtual-list]");
        r.SetRect(scroller, new Rect(0, 0, 400, 500));
        r.Scroll(scroller, 0, 5000);
        var before = list.Window;

        // The three rows above the view are 40px, not 100: more of them fit in the overscan.
        for (var i = 47; i < 50; i++)
        {
            r.SetRect(r.Find($"[data-index=\"{i}\"]"), new Rect(0, 0, 400, 40));
        }

        Assert.Equal(before.First, list.Window.First);
        r.AdvanceTime(1);
        Assert.True(list.Window.First < before.First);
        Assert.Equal(5000 - 180, scroller.ScrollTop);
    }

    [Fact]
    public void Rows_that_come_into_view_by_a_measurement_are_added_at_once()
    {
        var items = Items(1000);
        var list = List(() => items);
        list.EstimatedSize = _ => 100;
        list.Overscan = 0;
        using var r = TestRenderer.Render(list);
        r.SetRect(r.Find("[data-virtual-list]"), new Rect(0, 0, 400, 500));
        var before = list.Window;

        Scheduler.Batch(() =>
        {
            for (var i = 0; i < 4; i++)
            {
                r.SetRect(r.Find($"[data-index=\"{i}\"]"), new Rect(0, 0, 400, 10));
            }
        });

        Assert.True(list.Window.Last > before.Last);
    }

    [Fact]
    public void A_list_in_the_page_with_a_border_starts_its_rows_below_it()
    {
        var items = Items(100);
        var list = List(() => items);
        list.EstimatedSize = _ => 100;
        list.ScrollsWithPage = true;
        using var r = TestRenderer.Render(list);

        // 200px down the page, with 12px of border and padding above the first row.
        r.SetRect(r.Find("[data-spacer=top]"), new Rect(12, 212, 376, 0));
        r.SetRect(r.Find("[data-virtual-list]"), new Rect(0, 200, 400, 10_024));

        list.ScrollToIndex(20);
        Assert.Equal(200 + 12 + 2000, r.WindowScrollTop);
    }
}
