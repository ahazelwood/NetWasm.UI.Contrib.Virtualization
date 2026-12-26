using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>Loads that end late, pages still loading, focus outside the rows, and reports that change nothing.</summary>
public class EdgeCaseTests
{
    public sealed record Item(int Id);

    private sealed class Host : Component
    {
        protected override Node Build() => Div();
    }

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static TestElement Row(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    private static TestElement Scroller(TestRenderer r) => r.Find("[data-virtual-list]");

    private static VirtualList<Item> List(Func<IReadOnlyList<Item>> items, Action<VirtualList<Item>>? configure = null)
    {
        var list = new VirtualList<Item>
        {
            Items = items,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 0,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        configure?.Invoke(list);
        return list;
    }

    private static VirtualMasonry<Item> Masonry(Func<IReadOnlyList<Item>> items, Action<VirtualMasonry<Item>>? configure = null)
    {
        var masonry = new VirtualMasonry<Item>
        {
            Items = items,
            Key = i => i.Id,
            Lanes = 3,
            InitialWidth = 600,
            DefaultSize = 100,
            Overscan = 0,
        };
        configure?.Invoke(masonry);
        return masonry;
    }

    // ---- Loader

    [Fact]
    public void A_load_that_ends_later_reports_then()
    {
        using var inline = new Late();
        using var r = TestRenderer.Render(new Host());
        var pending = new TaskCompletionSource();
        var successes = 0;
        using var loader = new BoundedLoader(_ => pending.Task, () => successes++);
        loader.Start();
        Assert.Equal(0, successes);

        pending.SetResult();

        Assert.Equal(1, successes);
        Assert.Equal(LoadState.Idle, loader.State);
    }

    [Fact]
    public void A_load_that_fails_or_is_cancelled_later_counts_as_an_attempt()
    {
        using var inline = new Late();
        using var r = TestRenderer.Render(new Host());
        var pending = new List<TaskCompletionSource>();
        using var loader = new BoundedLoader(
            _ =>
            {
                pending.Add(new TaskCompletionSource());
                return pending[^1].Task;
            },
            maxAttempts: 2,
            firstDelayMs: 10);
        loader.Start();

        pending[0].SetException(new IOException("offline"));
        Assert.Equal(LoadState.Waiting, loader.State);
        Assert.Equal("offline", loader.Error?.Message);

        r.AdvanceTime(10);
        pending[1].SetCanceled();
        Assert.Equal(LoadState.Failed, loader.State);
        Assert.IsType<OperationCanceledException>(loader.Error);
    }

    [Fact]
    public void A_loader_disposed_by_its_own_load_reports_nothing()
    {
        using var r = TestRenderer.Render(new Host());
        var reports = 0;
        BoundedLoader? loader = null;
        loader = new BoundedLoader(
            _ =>
            {
                loader!.Dispose();
                return Task.CompletedTask;
            },
            () => reports++,
            failed: () => reports++);

        loader.Start();

        Assert.Equal(0, reports);
    }

    [Fact]
    public void A_size_index_of_no_capacity_still_takes_items()
    {
        var sizes = new SizeIndex(0);
        sizes.Add(10);
        sizes.Add(20);

        Assert.Equal(30, sizes.Total);
    }

    // ---- The load-more row

    [Fact]
    public void Grid_and_masonry_show_their_own_load_error_whose_retry_starts_over()
    {
        var gridLoads = 0;
        var grid = new VirtualGrid<Item>
        {
            Items = () => Items(4),
            Key = i => i.Id,
            Columns = 2,
            MaxAttempts = 2,
            RetryDelayMs = 40,
            OnNearEnd = _ => { gridLoads++; return Task.FromException(new IOException()); },
            LoadError = new Slot<BoundedLoader>(l => Button(Class("again"), OnClick(l.Retry), "Noch einmal")),
        };
        using (var r = TestRenderer.Render(grid))
        {
            r.AdvanceTime(39);
            Assert.Equal(1, gridLoads);
            r.AdvanceTime(1);
            Assert.Equal(2, gridLoads);
            Assert.Equal("Noch einmal", r.Find("[data-load-error]").Text);

            r.Click(r.Find("button.again"));
            Assert.Equal(3, gridLoads);
        }

        var loads = 0;
        var masonry = Masonry(() => Items(3), m =>
        {
            m.MaxAttempts = 1;
            m.OnNearEnd = _ => { loads++; return Task.FromException(new IOException()); };
            m.LoadError = new Slot<BoundedLoader>(l => Button(Class("again"), OnClick(l.Retry), "Noch einmal"));
        });
        using var board = TestRenderer.Render(masonry);
        Assert.Equal("Noch einmal", board.Find("[data-load-error]").Text);
        board.Click(board.Find("button.again"));
        Assert.Equal(2, loads);
    }

    [Fact]
    public void Turning_loading_more_off_again_leaves_no_loader()
    {
        var grid = new VirtualGrid<Item> { Items = () => Items(4), OnNearEnd = _ => Task.CompletedTask };
        Assert.NotNull(grid.OnNearEnd);
        grid.OnNearEnd = null;
        using (TestRenderer.Render(grid))
        {
            Assert.Null(grid.Lines!.NearEndLoader);
        }

        var masonry = Masonry(() => Items(3), m => m.OnNearEnd = _ => Task.CompletedTask);
        masonry.OnNearEnd = null;
        using var r = TestRenderer.Render(masonry);
        Assert.Null(masonry.NearEndLoader);
        Assert.Equal("3", Row(r, 0).GetAttribute("aria-setsize"));
    }

    [Fact]
    public void The_masonry_retry_button_starts_over_and_taking_focus_lets_a_kept_tile_go()
    {
        var loads = 0;
        var masonry = Masonry(() => Items(300), m =>
        {
            m.MaxAttempts = 1;
            m.OnNearEnd = _ => { loads++; return Task.FromException(new IOException()); };
        });
        using var r = TestRenderer.Render(masonry);
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 600, 500));
        var tile = Row(r, 0);
        r.Focus(tile);
        r.Scroll(board, 0, masonry.ContentHeight - 500);
        Assert.True(tile.IsConnected);
        Assert.Equal(1, loads);

        var retry = r.Find("[data-load-error] button");
        r.Focus(retry);
        Assert.False(tile.IsConnected);

        r.Click(retry);
        Assert.Equal(2, loads);
    }

    // ---- Defaults

    [Fact]
    public void Grid_defaults_are_those_documented()
    {
        var grid = new VirtualGrid<Item>();

        Assert.Equal((0, 200.0, 240.0), (grid.Columns, grid.MinColumnWidth, grid.EstimatedLineSize));
        Assert.Equal((1000.0, 800.0, 600.0, 800.0), (grid.InitialWidth, grid.InitialViewport, grid.Overscan, grid.NearEndThreshold));
        Assert.Equal((3, 500), (grid.MaxAttempts, grid.RetryDelayMs));
        Assert.Equal(150, new VirtualList<Item>().ScrollIdleMs);
    }

    // ---- Pages still loading, with a Key

    [Fact]
    public void Keyed_pages_show_placeholders_until_they_load_and_the_state_names_a_loaded_item()
    {
        using var inline = new Late();
        var server = Items(1000);
        var late = new TaskCompletionSource<ItemsPage<Item>>();
        ItemsProvider<Item> provider = (start, count, _) =>
            start == 100 ? late.Task : Task.FromResult(new ItemsPage<Item>(server.GetRange(start, count), server.Count));
        var list = new VirtualList<Item>
        {
            ItemsProvider = provider,
            Key = i => i.Id,
            PageSize = 50,
            DefaultSize = 100,
            Overscan = 0,
            Row = new Slot<Item>(i => P("item " + i.Id)),
            Placeholder = new Slot<int>(i => Span(Class("wait"), "row " + i)),
        };
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        // Rows 98 and 99 are loaded, 100 to 102 not yet.
        r.Scroll(feed, 0, 9800);
        Assert.Equal("item 99", Row(r, 99).Text);
        Assert.Equal("row 100", Row(r, 100).Text);
        Assert.Equal("101", Row(r, 100).GetAttribute("aria-posinset"));
        Assert.Equal(98, list.GetState().TopKey);

        // Only placeholders in view: there is no item to name.
        r.Scroll(feed, 0, 11_000);
        Assert.Null(list.GetState().TopKey);
        r.Focus(Row(r, 112));

        late.SetResult(new ItemsPage<Item>(server.GetRange(100, 50), server.Count));
        Assert.Equal("item 112", Row(r, 112).Text);
        Assert.Equal(110, list.GetState().TopKey);
        Assert.Equal(11_000, feed.ScrollTop);
    }

    [Fact]
    public void Before_the_first_page_nothing_else_is_asked_for()
    {
        using var inline = new Late();
        var requests = new List<int>();
        var first = new TaskCompletionSource<ItemsPage<Item>>();
        var list = new VirtualList<Item>
        {
            ItemsProvider = (start, _, _) => { requests.Add(start); return first.Task; },
            DefaultSize = 100,
            EmptyContent = new Slot(() => P(Class("none"), "none")),
        };
        using var r = TestRenderer.Render(list);
        r.SetRect(Scroller(r), new Rect(0, 0, 400, 500));

        Assert.Equal([0], requests);
        Assert.Empty(r.FindAll(".none"));

        first.SetResult(new ItemsPage<Item>([], 0));
        Assert.Single(r.FindAll(".none"));
    }

    [Fact]
    public void Refresh_gives_up_on_an_item_that_left_after_two_pages()
    {
        var server = Items(1000);
        var requests = new List<int>();
        var list = new VirtualList<Item>
        {
            ItemsProvider = (start, count, _) =>
            {
                requests.Add(start);
                return Task.FromResult(new ItemsPage<Item>(server.Skip(start).Take(count).ToList(), server.Count));
            },
            Key = i => i.Id,
            PageSize = 20,
            DefaultSize = 100,
            Overscan = 0,
        };
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 300));
        r.Scroll(feed, 0, 50_000);

        // Everything in view is gone, and 100 items came in above.
        server.RemoveRange(495, 20);
        server.InsertRange(0, Items(100, firstId: 5000));
        requests.Clear();
        list.Refresh();

        Assert.Equal(50_000, feed.ScrollTop);
        Assert.True(requests.Count <= 3, string.Join(",", requests));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-50)]
    [InlineData(0)]
    [InlineData(1e-3)]
    [InlineData(1e17)]
    [InlineData(1e300)]
    public void An_estimate_that_is_no_size_falls_back_to_the_default(double estimate)
    {
        const double fallback = 100;
        var list = List(() => Items(10_000), l =>
        {
            l.DefaultSize = fallback;
            l.EstimatedSize = i => i.Id % 2 == 0 ? estimate : fallback;
        });
        using (var r = TestRenderer.Render(list))
        {
            Assert.Equal(10_000 * fallback, list.Sizes.Total);
            Assert.True(r.FindAll("article").Count < 20);
        }

        var masonry = Masonry(() => Items(3000), m => m.EstimatedSize = _ => estimate);
        using var board = TestRenderer.Render(masonry);
        Assert.Equal(1000 * fallback, masonry.ContentHeight);
        Assert.True(masonry.Rendered.Count < 60);
    }

    // ---- Edges and reports that change nothing

    [Fact]
    public void Start_mode_a_pixel_from_the_top_goes_to_the_top_for_new_items()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        using var r = TestRenderer.Render(List(() => items.Value, l => l.AnchorMode = VirtualAnchorMode.Start));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 1);

        items.Value = [.. Items(5, firstId: 500), .. items.Value];

        Assert.Equal(0, feed.ScrollTop);
    }

    [Fact]
    public void A_header_reported_at_the_same_height_again_moves_nothing()
    {
        using var r = TestRenderer.Render(List(() => Items(100), l => l.Header = new Slot(() => P("title"))));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        var header = r.Find("[data-header]");
        r.SetRect(header, new Rect(0, 0, 400, 40));
        r.Scroll(feed, 0, 1000);

        r.SetRect(header, new Rect(0, -1000, 400, 40));

        Assert.Equal(1000, feed.ScrollTop);
    }

    [Theory]
    [InlineData("touchstart")]
    [InlineData("keydown")]
    [InlineData("pointerdown")]
    public void Any_input_on_the_page_ends_a_jump_of_a_list_in_the_page(string input)
    {
        var list = List(() => Items(1000), l => l.ScrollsWithPage = true);
        using var r = TestRenderer.Render(list);
        r.SetRect(Scroller(r), new Rect(0, 0, 400, 100_000));
        r.ScrollWindow(0, 0, 500);
        list.ScrollToIndex(500);

        r.DispatchWindow(new DomEvent(input));
        r.SetRect(Scroller(r), new Rect(0, -20_000, 400, 100_000));
        r.ScrollWindow(0, 20_000, 500);
        r.SetRect(Row(r, 201), new Rect(0, 100, 400, 300));

        Assert.Equal(20_000, r.WindowScrollTop);
    }

    [Fact]
    public void Masonry_ignores_reports_that_say_nothing_new()
    {
        var masonry = Masonry(() => Items(300));
        using var r = TestRenderer.Render(masonry);
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 600, 500));
        r.SetRect(Row(r, 0), new Rect(0, 0, 200, 150));
        Assert.Equal((0, 150.0), masonry.PlaceOf(6 - 3));

        // Hidden (no height), the same size elsewhere, and a scroll event without a position.
        r.SetRect(Row(r, 0), new Rect(0, 0, 0, 0));
        r.SetRect(Row(r, 0), new Rect(0, 40, 200, 150));
        r.Dispatch(board, new DomEvent("scroll"));

        Assert.Equal((0, 150.0), masonry.PlaceOf(3));
        Assert.Equal(0, board.ScrollTop);
    }

    [Fact]
    public void A_masonry_jump_ends_when_its_item_leaves()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(300));
        var masonry = Masonry(() => items.Value);
        using var r = TestRenderer.Render(masonry);
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 600, 500));
        masonry.ScrollToIndex(150);
        Assert.Equal(5000, board.ScrollTop);

        items.Value = [.. items.Value.Where(i => i.Id != 150)];
        var after = board.ScrollTop;
        r.SetRect(Row(r, masonry.Rendered[^1]), new Rect(0, 400, 200, 180));

        Assert.Equal(after, board.ScrollTop);
    }

    [Fact]
    public void A_masonry_jump_is_corrected_a_bounded_number_of_times()
    {
        var masonry = Masonry(() => Items(300), m => m.Lanes = 1);
        using var r = TestRenderer.Render(masonry);
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 600, 500));
        masonry.ScrollToIndex(150);

        // The tile above never settles; each size it reports is a correction, up to the limit.
        for (var i = 1; i <= 40; i++)
        {
            r.SetRect(Row(r, 149), new Rect(0, -100, 600, 100 + i));
        }

        // Its place is still kept as what is on screen is, without the jump.
        Assert.Equal(masonry.PlaceOf(150).Top, board.ScrollTop);
    }

    [Fact]
    public void A_list_jump_ends_when_its_item_leaves()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var list = List(() => items.Value);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        list.ScrollToKey(500);
        Assert.Equal(50_000, feed.ScrollTop);

        items.Value = [.. items.Value.Where(i => i.Id != 500)];
        r.SetRect(Row(r, 502), new Rect(0, 0, 400, 300));

        // The next item was 100 px below the top of the view and still is; a row below it that grows moves nothing.
        Assert.Equal("item 501", Row(r, 500).Text);
        Assert.Equal(50_000 - 100, feed.ScrollTop);
    }

    [Fact]
    public void Focus_moving_within_a_list_keeps_its_row_and_leaving_lets_it_go()
    {
        using var r = TestRenderer.Render(List(() => Items(1000)));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Focus(Row(r, 1));
        r.Scroll(feed, 0, 20_000);
        r.Dispatch(Row(r, 1), new DomEvent("focusout") { RelatedInside = true });
        Assert.Equal("item 1", Row(r, 1).Text);
        r.Dispatch(Row(r, 1), new DomEvent("focusout"));
        Assert.Empty(r.FindAll("article[data-index=\"1\"]"));
    }

    [Fact]
    public void Focus_moving_within_a_masonry_keeps_its_tile_and_leaving_lets_it_go()
    {
        using var m = TestRenderer.Render(Masonry(() => Items(1000)));
        var board = m.Find("[data-virtual-masonry]");
        m.SetRect(board, new Rect(0, 0, 600, 500));
        var tile = m.Find("article[aria-posinset=\"2\"]");
        m.Focus(tile);
        m.Scroll(board, 0, 20_000);
        m.Dispatch(tile, new DomEvent("focusout") { RelatedInside = true });
        Assert.Single(m.FindAll("article[aria-posinset=\"2\"]"));
        m.Dispatch(tile, new DomEvent("focusout"));
        Assert.Empty(m.FindAll("article[aria-posinset=\"2\"]"));
    }

    [Theory]
    [InlineData(VirtualOrientation.Vertical)]
    [InlineData(VirtualOrientation.Horizontal)]
    public void A_pinned_header_without_a_row_slot_shows_the_items_text(VirtualOrientation orientation)
    {
        var list = List(() => Items(1000), l =>
        {
            l.Row = null;
            l.Orientation = orientation;
            l.IsGroupHeader = i => i.Id % 100 == 0;
        });
        using var r = TestRenderer.Render(list);
        r.SetRect(Scroller(r), new Rect(0, 0, 500, 500));

        list.ScrollToIndex(250);

        Assert.Equal(new Item(200).ToString(), r.Find("[data-pinned-header] article").Text);
    }

    [Fact]
    public void A_grids_anchor_mode_may_be_set_before_and_after_it_renders()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(400));
        var grid = new VirtualGrid<Item> { Items = () => items.Value, Key = i => i.Id, Columns = 4, EstimatedLineSize = 100, AnchorMode = VirtualAnchorMode.End };
        using var r = TestRenderer.Render(grid);
        var scroller = Scroller(r);
        r.SetRect(scroller, new Rect(0, 0, 800, 500));
        Assert.Equal(VirtualAnchorMode.End, grid.AnchorMode);
        r.Scroll(scroller, 0, 9500);
        items.Value = Items(440);
        Assert.Equal(10_500, scroller.ScrollTop);

        grid.AnchorMode = VirtualAnchorMode.None;
        items.Value = Items(480);
        Assert.Equal(10_500, scroller.ScrollTop);
    }

    [Fact]
    public void A_masonrys_own_load_error_can_be_read_back()
    {
        var slot = new Slot<BoundedLoader>(_ => Text("later"));
        Assert.Same(slot, Masonry(() => Items(1), m => m.LoadError = slot).LoadError);
    }

    [Fact]
    public void A_list_jump_is_corrected_a_bounded_number_of_times()
    {
        var list = List(() => Items(1000));
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        list.ScrollToIndex(500, ScrollAlign.Center);

        // A row in view never settles; past the limit the list only keeps what is on screen where it is.
        for (var i = 1; i <= 40; i++)
        {
            r.SetRect(Row(r, 500), new Rect(0, 200, 400, 100 + i));
        }

        var settled = feed.ScrollTop;
        r.SetRect(Row(r, 500), new Rect(0, 200, 400, 300));
        Assert.Equal(settled, feed.ScrollTop);
    }

    [Fact]
    public void A_scroll_event_without_a_position_moves_nothing()
    {
        using var r = TestRenderer.Render(List(() => Items(1000)));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 20_000);

        r.Dispatch(feed, new DomEvent("scroll"));

        Assert.Equal("item 200", Row(r, 200).Text);
    }

    [Fact]
    public void A_load_that_returns_no_task_counts_as_done_and_needs_no_callback()
    {
        using var r = TestRenderer.Render(new Host());
        using var loader = new BoundedLoader(_ => null!);

        loader.Start();

        Assert.Equal(LoadState.Idle, loader.State);
        Assert.False(loader.IsBusy);
        Assert.Null(loader.Error);
    }

    [Fact]
    public void A_disposed_loader_that_had_failed_isnt_retried()
    {
        using var r = TestRenderer.Render(new Host());
        var loads = 0;
        var loader = new BoundedLoader(
            _ =>
            {
                loads++;
                return Task.FromException(new IOException("offline"));
            },
            maxAttempts: 1);
        loader.Start();
        Assert.Equal(LoadState.Failed, loader.State);
        loader.Dispose();

        loader.Retry();

        Assert.Equal(1, loads);
    }

    [Fact]
    public void A_page_needs_its_items() =>
        Assert.Throws<ArgumentNullException>(() => new ItemsPage<Item>(null!, 5));

    [Fact]
    public void A_masonry_told_the_size_it_has_or_none_keeps_its_tiles()
    {
        using var r = TestRenderer.Render(Masonry(() => Items(1000)));
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 600, 500));
        var before = r.FindAll("article").Select(a => a.GetAttribute("style")).ToArray();

        r.SetRect(board, new Rect(0, 0, 600.2, 500));
        r.SetRect(board, new Rect(0, 0, 0, 0));

        Assert.Equal(before, r.FindAll("article").Select(a => a.GetAttribute("style")).ToArray());
    }

    [Fact]
    public void A_list_told_it_has_no_height_keeps_its_rows()
    {
        using var r = TestRenderer.Render(List(() => Items(1000)));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        var before = r.FindAll("article").Count();

        r.SetRect(feed, new Rect(0, 0, 0, 0));

        Assert.Equal(before, r.FindAll("article").Count());
    }

    [Fact]
    public void Focus_leaving_when_no_item_had_it_changes_nothing()
    {
        using (var r = TestRenderer.Render(List(() => Items(1000))))
        {
            r.Dispatch(Scroller(r), new DomEvent("focusout"));
            Assert.Equal("item 0", Row(r, 0).Text);
        }

        using var m = TestRenderer.Render(Masonry(() => Items(1000)));
        m.Dispatch(m.Find("[data-virtual-masonry]"), new DomEvent("focusout"));
        Assert.Single(m.FindAll("article[aria-posinset=\"1\"]"));
    }

    [Fact]
    public void An_empty_masonry_is_at_its_end_and_loads_its_first_items()
    {
        var items = new Signal<IReadOnlyList<Item>>([]);
        var loads = 0;
        var masonry = Masonry(() => items.Value, m =>
        {
            m.HasMore = () => items.Value.Count < 30;
            m.OnNearEnd = _ =>
            {
                loads++;
                items.Value = Items(30);
                return Task.CompletedTask;
            };
        });
        using var r = TestRenderer.Render(masonry);

        Assert.Equal(1, loads);
        Assert.Equal(1000, masonry.ContentHeight);

        items.Value = [];
        Assert.Equal(0, masonry.ContentHeight);
        Assert.Empty(masonry.Rendered);
    }

    [Fact]
    public void A_masonry_scrolled_before_it_has_a_height_keeps_the_one_assumed()
    {
        var masonry = Masonry(() => Items(300), m => m.InitialViewport = 500);
        using var r = TestRenderer.Render(masonry);

        // The event says a client height of 0, as nothing was laid out: the view is still taken as 500px high.
        r.Scroll(r.Find("[data-virtual-masonry]"), 0, 1000);

        Assert.Contains(30, masonry.Rendered);
        Assert.Contains(44, masonry.Rendered);
        Assert.DoesNotContain(60, masonry.Rendered);
    }

    [Fact]
    public void A_masonry_jump_is_kept_when_the_number_of_lanes_changes()
    {
        var masonry = Masonry(() => Items(300), m =>
        {
            m.Lanes = 0;
            m.MinLaneWidth = 200;
        });
        using var r = TestRenderer.Render(masonry);
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 600, 500));
        masonry.ScrollToIndex(150);
        Assert.Equal(5000, board.ScrollTop);

        r.SetRect(board, new Rect(0, 0, 400, 500));

        Assert.Equal(2, masonry.LaneCount);
        Assert.Equal(7500, masonry.PlaceOf(150).Top);
        Assert.Equal(7500, board.ScrollTop);
    }

    [Fact]
    public void A_refresh_with_nothing_set_does_nothing()
    {
        var list = new VirtualList<Item>();
        list.Refresh();
        Assert.Equal(0, list.Count);
    }

    [Fact]
    public void A_list_held_at_its_end_stays_there_when_its_width_changes()
    {
        var list = List(() => Items(100), l => l.AnchorMode = VirtualAnchorMode.End);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 9500, scrollHeight: 10_000);
        r.SetRect(Row(r, 99), new Rect(0, 400, 400, 100));

        // Narrower: every row is an estimate again, and the last one is now 160px.
        r.SetRect(Row(r, 99), new Rect(0, 400, 300, 160));

        Assert.Equal(9500 + 60, feed.ScrollTop);
    }

    [Fact]
    public void A_list_with_group_headers_may_lose_all_its_items()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(300));
        var list = List(() => items.Value, l => l.IsGroupHeader = i => i.Id % 100 == 0);
        using var r = TestRenderer.Render(list);
        r.SetRect(Scroller(r), new Rect(0, 0, 400, 500));
        r.Scroll(Scroller(r), 0, 5000);
        Assert.Single(r.FindAll("[data-pinned-header]"));

        items.Value = [];

        Assert.Empty(r.FindAll("[data-pinned-header]"));
        Assert.Empty(r.FindAll("article"));
    }

    [Fact]
    public void A_grid_that_shrinks_and_gets_narrower_at_once_goes_nowhere_it_has_not()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var grid = new VirtualGrid<Item> { Items = () => items.Value, Key = i => i.Id, MinColumnWidth = 100, EstimatedLineSize = 100 };
        using var r = TestRenderer.Render(grid);
        var holder = r.Find("[data-virtual-grid]");
        r.SetRect(holder, new Rect(0, 0, 400, 500));
        r.Scroll(Scroller(r), 0, 10_000);
        var columns = grid.ColumnCount;

        r.SetRect(holder, new Rect(0, 0, 0, 0));
        Assert.Equal(columns, grid.ColumnCount);

        Scheduler.Batch(() =>
        {
            items.Value = Items(3);
            r.SetRect(holder, new Rect(0, 0, 200, 500));
        });

        Assert.Equal(2, grid.ColumnCount);
        Assert.Equal(3, r.FindAll("article").Count());
    }

    // ---- Items with nothing to show

    [Fact]
    public void An_item_that_is_null_is_an_empty_article_in_every_layout()
    {
        IReadOnlyList<Item?> items = [null];
        using (var r = TestRenderer.Render(new VirtualList<Item?> { Items = () => items, Key = _ => "none" }))
        {
            Assert.Equal(string.Empty, r.Find("article").Text);
        }

        using (var r = TestRenderer.Render(new VirtualGrid<Item?> { Items = () => items, Key = _ => "none", Columns = 2 }))
        {
            Assert.Equal(string.Empty, r.Find("article").Text);
        }

        using var m = TestRenderer.Render(new VirtualMasonry<Item?> { Items = () => items, Key = _ => "none", Lanes = 2, InitialWidth = 400 });
        Assert.Equal(string.Empty, m.Find("article").Text);
    }

    // ---- A server that has fewer rows when it is read again

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_focused_row_past_the_new_end_goes_when_the_server_has_fewer(bool keyed)
    {
        var server = Items(1000);
        var list = new VirtualList<Item>
        {
            ItemsProvider = (start, count, _) =>
                Task.FromResult(new ItemsPage<Item>(server.Skip(start).Take(count).ToList(), server.Count)),
            Key = keyed ? i => i.Id : null,
            PageSize = 20,
            DefaultSize = 100,
            Overscan = 0,
        };
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 300));
        r.Scroll(feed, 0, 90_000);
        r.Focus(Row(r, 901));

        server.RemoveRange(500, 500);
        list.Refresh();

        Assert.Equal(500, list.Count);
        Assert.Empty(r.FindAll("article[data-index=\"901\"]"));
        Assert.Equal(49_700, feed.ScrollTop);
        Assert.Single(r.FindAll("article[data-index=\"499\"]"));
    }

    // ---- The feed's keys

    [Fact]
    public void Page_Up_to_a_tile_partly_above_the_view_brings_its_top_into_view()
    {
        using var r = TestRenderer.Render(Masonry(() => Items(300)));
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 600, 500));
        r.Scroll(board, 0, 1050);
        r.Focus(r.Find("article[data-index=\"33\"]"));

        r.KeyDown(r.Focused!, "PageUp");

        Assert.Equal("32", r.Focused?.GetAttribute("data-index"));
        Assert.Equal(1000, board.ScrollTop);
    }
}
