using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>VirtualGrid (lines of a VirtualList) and VirtualMasonry (items in the shortest lane).</summary>
public class GridAndMasonryTests
{
    public sealed record Item(int Id);

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static VirtualGrid<Item> Grid(Func<IReadOnlyList<Item>> items, Action<VirtualGrid<Item>>? configure = null)
    {
        var grid = new VirtualGrid<Item>
        {
            Items = items,
            Key = i => i.Id,
            Columns = 4,
            EstimatedLineSize = 100,
            Overscan = 0,
            InitialViewport = 500,
            Cell = new Slot<Item>(i => Span("cell " + i.Id)),
        };
        configure?.Invoke(grid);
        return grid;
    }

    private static TestElement Scroller(TestRenderer r) => r.Find("[data-virtual-list]");

    // ---- Grid

    [Fact]
    public void A_grid_renders_lines_of_cells_each_an_article_of_the_feed()
    {
        var items = Items(100);
        var grid = Grid(() => items);
        using var r = TestRenderer.Render(grid);

        var line = r.FindAll("[data-virtual-list] [role=presentation]")[0];
        Assert.Null(line.GetAttribute("tabindex"));
        Assert.Null(line.GetAttribute("aria-posinset"));
        Assert.Contains("grid-template-columns:repeat(4,minmax(0,1fr))", r.Find("[role=presentation] div").GetAttribute("style"));

        var cell = r.Find("article[data-index=\"5\"]");
        Assert.Equal("cell 5", cell.Text);
        Assert.Equal("6", cell.GetAttribute("aria-posinset"));
        Assert.Equal("100", cell.GetAttribute("aria-setsize"));
        Assert.Equal("0", cell.GetAttribute("tabindex"));

        Assert.Equal(4, grid.ColumnCount);
        Assert.Equal(0, grid.Window.First);
        Assert.Equal(25, grid.Lines!.Count);
    }

    [Fact]
    public void A_jump_goes_to_the_line_of_the_item()
    {
        var items = Items(100);
        var grid = Grid(() => items);
        using var r = TestRenderer.Render(grid);
        r.SetRect(Scroller(r), new Rect(0, 0, 800, 500));

        grid.ScrollToIndex(37);

        Assert.Equal(900, Scroller(r).ScrollTop);
        Assert.Equal(36, grid.Window.First);
    }

    [Theory]
    [InlineData(ScrollAlign.Start, 2400, false)]
    [InlineData(ScrollAlign.End, 2700, true)]
    public void After_a_jump_to_a_last_line_taller_than_the_view_Start_keeps_its_top_and_End_the_grids_end(
        ScrollAlign align, double measured, bool atEnd)
    {
        var items = Items(100);
        var grid = Grid(() => items, g => g.AnchorMode = VirtualAnchorMode.End);
        using var r = TestRenderer.Render(grid);
        r.SetRect(Scroller(r), new Rect(0, 0, 800, 500));
        grid.ScrollToIndex(99, align);
        Assert.Equal(2000, Scroller(r).ScrollTop);

        var line = r.Find("article[data-index=\"99\"]").Parent!.Parent!;
        r.SetRect(line, new Rect(0, 0, 800, 800));
        Assert.Equal(measured, Scroller(r).ScrollTop);
        Assert.Equal(atEnd, grid.Lines!.IsAtEnd);
    }

    [Fact]
    public void Columns_follow_the_width_and_the_item_at_the_top_stays_there()
    {
        var items = Items(1000);
        var grid = Grid(() => items, g =>
        {
            g.Columns = 0;
            g.MinColumnWidth = 200;
        });
        using var r = TestRenderer.Render(grid);
        var holder = r.Find("[data-virtual-grid]");

        // Found in the demo: without a height the holder let the scroller grow to all its lines.
        Assert.Equal("height:100%", holder.GetAttribute("style"));
        r.SetRect(holder, new Rect(0, 0, 800, 500));
        Assert.Equal(4, grid.ColumnCount);
        r.SetRect(Scroller(r), new Rect(0, 0, 800, 500));
        r.Scroll(Scroller(r), 0, 1000);

        // Line 10 of 4 starts with item 40; at 2 columns item 40 heads line 20.
        r.SetRect(holder, new Rect(0, 0, 450, 500));

        Assert.Equal(2, grid.ColumnCount);
        Assert.Equal(2000, Scroller(r).ScrollTop);
        Assert.Contains("repeat(2,", r.Find("[role=presentation] div").GetAttribute("style"));

        // The same width again changes nothing.
        r.SetRect(holder, new Rect(0, 1, 450, 500));
        Assert.Equal(2, grid.ColumnCount);
    }

    [Fact]
    public void Lines_whose_items_stay_keep_their_rows_and_the_last_line_fills_up()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(10));
        var grid = Grid(() => items.Value);
        using var r = TestRenderer.Render(grid);
        var first = r.FindAll("[role=presentation]")[0];
        Assert.Equal(2, r.FindAll("[role=presentation]")[2].FindAll("article").Count);

        items.Value = Items(12);

        Assert.Equal(first, r.FindAll("[role=presentation]")[0]);
        Assert.Equal(4, r.FindAll("[role=presentation]")[2].FindAll("article").Count);
        Assert.Equal("12", r.Find("article[data-index=\"0\"]").GetAttribute("aria-setsize"));
    }

    [Fact]
    public void Gap_spaces_columns_and_lines()
    {
        var items = Items(20);
        using var r = TestRenderer.Render(Grid(() => items, g => g.Gap = 10));

        Assert.Contains("column-gap:10px", r.Find("[role=presentation] div").GetAttribute("style"));
        Assert.Contains("margin-top:10px", r.FindAll("[role=presentation]")[1].GetAttribute("style"));
    }

    [Fact]
    public void The_anchor_mode_reaches_the_lines_and_an_infinite_grid_has_no_known_size()
    {
        var items = Items(20);
        var grid = Grid(() => items, g =>
        {
            g.OnNearEnd = _ => Task.CompletedTask;
            g.Cell = null;
        });
        using var r = TestRenderer.Render(grid);

        grid.AnchorMode = VirtualAnchorMode.End;

        Assert.Equal(VirtualAnchorMode.End, grid.Lines!.AnchorMode);
        Assert.Equal(VirtualAnchorMode.End, grid.AnchorMode);
        Assert.Equal("-1", r.Find("article").GetAttribute("aria-setsize"));
        Assert.Equal("Item { Id = 0 }", r.Find("article").Text);
    }

    [Fact]
    public void A_grid_needs_items_and_a_render_before_a_jump()
    {
        Assert.Throws<InvalidOperationException>(() => Grid(() => Items(1)).ScrollToIndex(0));
        Assert.Throws<InvalidOperationException>(() => TestRenderer.Render(new VirtualGrid<Item>()));
        Assert.True(Grid(() => Items(1)).Window.IsEmpty);
    }

    // ---- Masonry

    private static VirtualMasonry<Item> Masonry(Func<IReadOnlyList<Item>> items, Action<VirtualMasonry<Item>>? configure = null)
    {
        var masonry = new VirtualMasonry<Item>
        {
            Items = items,
            Key = i => i.Id,
            Lanes = 3,
            InitialWidth = 600,
            InitialViewport = 500,
            DefaultSize = 100,
            Overscan = 0,
            Item = new Slot<Item>(i => Span("tile " + i.Id)),
        };
        configure?.Invoke(masonry);
        return masonry;
    }

    private static TestElement Board(TestRenderer r) => r.Find("[data-virtual-masonry]");

    private static TestElement Tile(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    [Fact]
    public void Items_go_to_the_shortest_lane_and_only_those_in_view_render()
    {
        var items = Items(30);
        var masonry = Masonry(() => items);
        using var r = TestRenderer.Render(masonry);

        Assert.Equal((0, 0.0), masonry.PlaceOf(0));
        Assert.Equal((1, 0.0), masonry.PlaceOf(1));
        Assert.Equal((2, 0.0), masonry.PlaceOf(2));
        Assert.Equal((0, 100.0), masonry.PlaceOf(3));
        Assert.Equal(1000, masonry.ContentHeight);
        Assert.Equal(Enumerable.Range(0, 18), masonry.Rendered);
        Assert.Equal("position:relative;height:1000px", r.Find("[data-masonry-content]").GetAttribute("style"));

        var tile = Tile(r, 4);
        Assert.Equal("position:absolute;box-sizing:border-box;inset-inline-start:200px;top:100px;width:200px", tile.GetAttribute("style"));
        Assert.Equal("1", tile.GetAttribute("data-lane"));
        Assert.Equal("5", tile.GetAttribute("aria-posinset"));
        Assert.Equal("30", tile.GetAttribute("aria-setsize"));
        Assert.Null(Board(r).GetAttribute("role"));
        Assert.Equal("feed", r.Find("[data-masonry-content]").GetAttribute("role"));
        Assert.Equal(3, masonry.LaneCount);
        Assert.Equal(30, masonry.Count);
    }

    [Fact]
    public void Estimated_sizes_decide_the_lanes_and_measured_ones_move_what_is_below_in_the_lane()
    {
        var items = Items(30);
        var masonry = Masonry(() => items, m => m.EstimatedSize = i => i.Id == 0 ? 300 : 100);
        using var r = TestRenderer.Render(masonry);

        // Lane 0 is 300px tall after item 0: item 3 goes to lane 1, the first of the shortest.
        Assert.Equal((1, 100.0), masonry.PlaceOf(3));

        r.SetRect(Tile(r, 1), new Rect(200, 0, 200, 250));

        Assert.Equal((1, 250.0), masonry.PlaceOf(3));
    }

    [Fact]
    public void An_item_above_the_view_that_grows_moves_the_view_with_it()
    {
        var items = Items(60);
        var masonry = Masonry(() => items);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 300);

        // Item 6 (lane 0, 200 to 300) grows by 80: items 9, 10 and 11, at the top of the view, stay there.
        r.SetRect(Tile(r, 6), new Rect(0, -100, 200, 180));

        var view = Board(r).ScrollTop;
        Assert.InRange(view, 301, 380);
        Assert.Equal((0, view), masonry.PlaceOf(9));
        Assert.Equal((1, view), masonry.PlaceOf(10));
        Assert.Equal((2, view), masonry.PlaceOf(11));

        // Back at the start, the first tile is at the top.
        r.Dispatch(Board(r), new DomEvent("wheel"));
        r.Scroll(Board(r), 0, 0);
        Assert.Equal(0, Enumerable.Range(0, 3).Min(i => masonry.PlaceOf(i).Top));
    }

    [Fact]
    public void Items_added_before_the_view_keep_what_is_on_screen_still()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(60, firstId: 100));
        var masonry = Masonry(() => items.Value);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 300);

        items.Value = [.. Items(3), .. items.Value];

        Assert.Equal(400, Board(r).ScrollTop);
        Assert.Equal((0, 400.0), masonry.PlaceOf(12));
    }

    [Fact]
    public void At_the_top_what_is_on_screen_stays_unless_the_view_is_held_at_the_top()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(60, firstId: 100));
        var masonry = Masonry(() => items.Value);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));

        items.Value = [.. Items(3), .. items.Value];
        Assert.Equal(100, Board(r).ScrollTop);

        r.Scroll(Board(r), 0, 0);
        masonry.AnchorMode = VirtualAnchorMode.Start;
        items.Value = [.. Items(3, firstId: 50), .. items.Value];
        Assert.Equal(0, Board(r).ScrollTop);
    }

    [Fact]
    public void A_view_held_at_the_bottom_follows_appended_items()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(30));
        var masonry = Masonry(() => items.Value, m => m.AnchorMode = VirtualAnchorMode.End);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 500);

        items.Value = [.. items.Value, .. Items(3, firstId: 30)];

        Assert.Equal(1100, masonry.ContentHeight);
        Assert.Equal(600, Board(r).ScrollTop);
    }

    [Theory]
    [InlineData(VirtualAnchorMode.End, 1100)]
    [InlineData(VirtualAnchorMode.None, 900)]
    public void After_a_jump_to_the_last_item_a_view_held_at_the_end_stays_there_when_another_lane_ends_lower(VirtualAnchorMode mode, double expected)
    {
        var items = Items(30);
        var masonry = Masonry(() => items, m => m.AnchorMode = mode);
        using var r = TestRenderer.Render(masonry);
        var board = Board(r);
        masonry.ScrollToIndex(29);
        Assert.Equal(500, board.ScrollTop);

        // The last item is at 900, in another lane than this one, which now ends at 1600: 1100 is the end of the view's way.
        r.SetRect(Tile(r, 28), new Rect(0, 0, 200, 700));

        Assert.Equal(1600, masonry.ContentHeight);
        Assert.Equal(expected, board.ScrollTop);
    }

    [Fact]
    public void Lanes_follow_the_width_and_sizes_measured_at_another_width_are_estimates_again()
    {
        var items = Items(40);
        var masonry = Masonry(() => items, m =>
        {
            m.Lanes = 0;
            m.MinLaneWidth = 240;
            m.InitialWidth = 1000;
        });
        using var r = TestRenderer.Render(masonry);
        Assert.Equal(4, masonry.LaneCount);
        r.SetRect(Tile(r, 0), new Rect(0, 0, 250, 300));
        Assert.Equal((0, 300.0), masonry.PlaceOf(4));

        // Two lanes of 300px: the 250px measurement is an estimate again, so item 2 goes under item 0.
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));

        Assert.Equal(2, masonry.LaneCount);
        Assert.Equal((0, 100.0), masonry.PlaceOf(2));
    }

    [Fact]
    public void Gap_spaces_lanes_and_items()
    {
        var items = Items(30);
        var masonry = Masonry(() => items, m =>
        {
            m.Gap = 10;
            m.InitialWidth = 620;
        });
        using var r = TestRenderer.Render(masonry);

        Assert.Equal((0, 110.0), masonry.PlaceOf(3));
        Assert.Equal(1090, masonry.ContentHeight);
        Assert.StartsWith("position:absolute;box-sizing:border-box;inset-inline-start:210px;", Tile(r, 1).GetAttribute("style"));
    }

    [Fact]
    public void A_jump_goes_to_the_item_and_is_held_as_sizes_settle()
    {
        var items = Items(300);
        var masonry = Masonry(() => items);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));

        masonry.ScrollToIndex(150);
        Assert.Equal(5000, Board(r).ScrollTop);

        // A tile above it in its lane settles 50px taller: the jump follows.
        r.SetRect(Tile(r, 147), new Rect(0, -100, 200, 150));
        var held = Board(r).ScrollTop;
        Assert.InRange(held, 5001, 5050);
        Assert.Equal((0, held), masonry.PlaceOf(150));

        // The user's hand ends the hold.
        r.Dispatch(Board(r), new DomEvent("wheel"));
        r.SetRect(Tile(r, 150), new Rect(0, 0, 200, 300));
        Assert.Equal(held, Board(r).ScrollTop);

        Assert.Throws<ArgumentOutOfRangeException>(() => masonry.ScrollToIndex(300));
        Assert.Throws<ArgumentOutOfRangeException>(() => masonry.PlaceOf(-1));
    }

    [Fact]
    public void A_focused_tile_stays_while_scrolled_away_until_focus_leaves()
    {
        var items = Items(300);
        var masonry = Masonry(() => items);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        var tile = Tile(r, 1);
        r.Focus(tile);

        r.Scroll(Board(r), 0, 5000);
        Assert.True(tile.IsConnected);
        Assert.Contains(1, masonry.Rendered);

        r.Dispatch(tile, new DomEvent("focusout"));
        Assert.False(tile.IsConnected);
    }

    [Fact]
    public void Near_the_end_more_is_loaded_until_there_is_no_more()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(30));
        var loads = 0;
        var masonry = Masonry(() => items.Value, m =>
        {
            m.OnNearEnd = _ =>
            {
                loads++;
                items.Value = [.. items.Value, .. Items(30, firstId: items.Value.Count)];
                return Task.CompletedTask;
            };
            m.HasMore = () => items.Value.Count < 90;
        });
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));

        for (var i = 0; i < 10; i++)
        {
            r.Scroll(Board(r), 0, masonry.ContentHeight - 500);
        }

        Assert.Equal(90, masonry.Count);
        Assert.Equal(2, loads);
        Assert.Equal("90", Tile(r, 89).GetAttribute("aria-setsize"));
    }

    [Fact]
    public void A_load_that_fails_shows_a_retry_row()
    {
        var items = Items(3);
        var masonry = Masonry(() => items, m =>
        {
            m.OnNearEnd = _ => Task.FromException(new InvalidOperationException("offline"));
            m.MaxAttempts = 1;
        });
        using var r = TestRenderer.Render(masonry);

        Assert.Equal(LoadState.Failed, masonry.NearEndLoader!.State);
        Assert.Contains("Couldn't load more", r.Find("[data-load-error]").Text);
    }

    [Fact]
    public void Masonry_needs_items_and_a_null_item_needs_a_key()
    {
        Assert.Throws<InvalidOperationException>(() => TestRenderer.Render(new VirtualMasonry<Item>()));
        Assert.ThrowsAny<Exception>(() => TestRenderer.Render(new VirtualMasonry<Item?> { Items = () => [null] }));
    }

    [Fact]
    public void Masonry_forgets_items_that_left_once_they_far_outnumber_the_list()
    {
        // Sizes and lanes of items that went are kept in case they come back, but not without bound: a list that
        // shrank a lot keeps only what is still in it, and places it as before.
        var items = new Signal<IReadOnlyList<Item>>(Items(200));
        var masonry = Masonry(() => items.Value);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.SetRect(Tile(r, 0), new Rect(0, 0, 200, 300));
        for (var y = 0; y < masonry.ContentHeight; y += 400)
        {
            r.Scroll(Board(r), 0, y);
        }

        items.Value = Items(5);

        Assert.Equal(5, masonry.Count);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, masonry.Rendered);

        // Item 0 is still 300px tall, and in its lane.
        Assert.Equal((0, 300.0), masonry.PlaceOf(3));
    }

    [Fact]
    public void Masonry_focus_on_a_tile_that_left_the_list_lets_it_go()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(30));
        var masonry = Masonry(() => items.Value);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Focus(Tile(r, 1));

        items.Value = [.. items.Value.Where(i => i.Id != 1)];
        r.Scroll(Board(r), 0, 400);

        Assert.DoesNotContain(masonry.Rendered, i => items.Value[i].Id == 1);
    }

    [Fact]
    public void Grid_lines_compare_by_their_place_and_items()
    {
        // Lines of two grids over the same items are equal; a line with other items or at another place is not.
        var items = Items(10);
        IReadOnlyList<VirtualGrid<Item>.GridLine> LinesOf(IReadOnlyList<Item> list, int columns)
        {
            var grid = Grid(() => list, g => g.Columns = columns);
            using var r = TestRenderer.Render(grid);
            return grid.Lines!.Items!();
        }

        var a = LinesOf(items, 4);
        var b = LinesOf(items, 4);
        var other = LinesOf(Items(10, firstId: 1), 4);
        Assert.Equal(a[0], b[0]);
        Assert.Equal(a[0].GetHashCode(), b[0].GetHashCode());
        Assert.NotEqual(a[0], a[1]);
        Assert.NotEqual(a[2], LinesOf(items, 3)[2]);
        Assert.NotEqual(a[0], other[0]);
        Assert.False(a[0].Equals(null));
        Assert.False(a[0].Equals((object)"line"));
    }

    [Fact]
    public void Masonry_holds_a_measured_item_while_new_ones_above_it_are_measured()
    {
        // Found in the demo: prepended at the top, a just-added tile across the view's top was held instead of the
        // measured tile being read, so when the new tiles above the reader were measured the reader moved down.
        var items = new Signal<IReadOnlyList<Item>>(Items(30));
        var masonry = Masonry(() => items.Value, m =>
        {
            m.Overscan = 300;
            m.EstimatedSize = i => i.Id == 1001 ? 300 : 100;
        });
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.SetRect(Tile(r, 0), new Rect(0, 0, 200, 100));

        // New tiles by lane: 1000 and 1003 above item 0 in lane 0, 1001 (300px) across the top in lane 1.
        items.Value = [.. Items(4, firstId: 1000), .. items.Value];
        // Every lane goes down as far as lane 1, which got the most.
        const double laneWidth = 200, newAbove = 300;
        Assert.Equal(newAbove, Board(r).ScrollTop);

        // Tile 1000 turns out 300px tall: item 0, which is being read, is 100px further down, and so is the view.
        r.SetRect(Tile(r, 0), new Rect(0, 0, laneWidth, 300));
        Assert.Equal(newAbove + 100, Board(r).ScrollTop);
    }

    [Fact]
    public void A_grid_without_a_key_keys_items_by_themselves_and_refuses_a_null_one()
    {
        IReadOnlyList<Item?> items = [new Item(1), new Item(2), new Item(3)];
        var grid = new VirtualGrid<Item?>
        {
            Items = () => items,
            Columns = 2,
            HasMore = () => false,
            Cell = new Slot<Item?>(i => Span("cell " + i!.Id)),
        };
        using (var r = TestRenderer.Render(grid))
        {
            Assert.Equal("3", r.Find("article[data-index=\"0\"]").GetAttribute("aria-setsize"));
        }

        // A line is keyed by its first item, so the null one starts a line.
        items = [new Item(1), new Item(2), null];
        var refused = new VirtualGrid<Item?>
        {
            Items = () => items,
            Columns = 2,
            Cell = new Slot<Item?>(i => Span("cell")),
        };
        Assert.ThrowsAny<Exception>(() => TestRenderer.Render(refused).Dispose());
    }

    [Fact]
    public void A_grid_in_the_page_has_no_box_of_its_own_to_fill()
    {
        var items = Items(100);
        var grid = Grid(() => items, g => g.ScrollsWithPage = true);
        using var r = TestRenderer.Render(grid);

        Assert.Null(r.Find("[data-virtual-grid]").GetAttribute("style"));
    }

    [Fact]
    public void Masonry_keeps_the_item_read_still_while_all_the_new_items_are_measured()
    {
        // Found in the demo: once the new tiles were measured, a later layout held whichever measured tile came first,
        // which could be a new one, and the tile being read moved. A list change holds its item until the user's input.
        var items = new Signal<IReadOnlyList<Item>>(Items(30));
        var masonry = Masonry(() => items.Value, m =>
        {
            m.Overscan = 300;
            m.EstimatedSize = i => i.Id == 1001 ? 300 : 100;
        });
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.SetRect(Tile(r, 0), new Rect(0, 0, 200, 100));

        // New tiles by lane: 1000 above item 0 in lane 0; 1001 (300px, across the view's top) in lane 1; 1002 in lane 2.
        items.Value = [.. Items(3, firstId: 1000), .. items.Value];
        const double laneWidth = 200;
        Assert.Equal(300, Board(r).ScrollTop);

        // All three new tiles measured in one update: 1000 250px, the others 50px. Item 0 is now at 250, and the view
        // with it; 1001, measured now and across the view's top, isn't what the user was reading.
        Scheduler.Batch(() =>
        {
            r.SetRect(Tile(r, 0), new Rect(0, 0, laneWidth, 250));
            r.SetRect(Tile(r, 1), new Rect(0, 0, laneWidth, 50));
            r.SetRect(Tile(r, 2), new Rect(0, 0, laneWidth, 50));
        });
        Assert.Equal(250, Board(r).ScrollTop);

        // The user's input ends the hold.
        r.Dispatch(Board(r), new DomEvent("wheel"));
        r.Scroll(Board(r), 0, 400);
        Assert.Equal(400, Board(r).ScrollTop);
    }

    [Fact]
    public void Masonry_keeps_a_jumped_to_item_at_the_top_through_appends_and_prepends()
    {
        // Reported from the demo: jump to an item, append, prepend, and the view had moved off it. Lanes of uneven
        // heights put other items, earlier in order, across the view's top; holding one of those moved the target by
        // the difference between their lanes' growth.
        var items = new Signal<IReadOnlyList<Item>>(Items(300));
        var masonry = Masonry(() => items.Value, m => m.EstimatedSize = i => 100 + (i.Id % 4 * 37));
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        var target = masonry.PlaceOf(150);

        masonry.ScrollToIndex(150);
        Assert.Equal(target.Top, Board(r).ScrollTop);

        items.Value = [.. items.Value, .. Items(7, firstId: 1000)];
        Assert.Equal(masonry.PlaceOf(150).Top, Board(r).ScrollTop);

        // Four new items over three lanes: one lane grows twice as much as the others.
        items.Value = [.. Items(4, firstId: 2000), .. items.Value];
        Assert.Equal(masonry.PlaceOf(154).Top, Board(r).ScrollTop);
    }

    // Where each tile on screen is, from the top of the view, by its text.
    private static Dictionary<string, double> OnScreen(TestRenderer r, VirtualMasonry<Item> masonry)
    {
        var at = new Dictionary<string, double>();
        foreach (var index in masonry.Rendered)
        {
            var from = masonry.PlaceOf(index).Top - Board(r).ScrollTop;
            if (from is > -100 and < 500)
            {
                at[Tile(r, index).Text] = Math.Round(from, 6);
            }
        }

        return at;
    }

    private static void AssertStill(Dictionary<string, double> before, Dictionary<string, double> after) =>
        Assert.All(before, tile => Assert.Equal(tile.Value, after[tile.Key]));

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(10)]
    public void Every_lane_stays_still_when_items_are_added_above_and_below(int batch)
    {
        // Found in the example: lanes get different amounts above the view, so holding one tile moved the other lanes.
        var items = new Signal<IReadOnlyList<Item>>(Items(300));
        var masonry = Masonry(() => items.Value, m => m.EstimatedSize = i => 100 + (i.Id % 4 * 37));
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 2000);
        var before = OnScreen(r, masonry);
        Assert.True(before.Count >= 9);

        for (var round = 1; round <= 5; round++)
        {
            items.Value = [.. Items(batch, firstId: 1000 * round), .. items.Value, .. Items(batch, firstId: 500 + (1000 * round))];
            AssertStill(before, OnScreen(r, masonry));
        }

        // The difference is above the first tiles, and never more than a tile.
        var starts = Enumerable.Range(0, masonry.Count).Select(masonry.PlaceOf).GroupBy(p => p.Lane).Select(g => g.Min(p => p.Top)).ToList();
        Assert.Equal(0, starts.Min());
        Assert.InRange(starts.Max(), 0, 100 + (3 * 37));

        // A jump shows another place: the lanes start level again.
        masonry.ScrollToIndex(0);
        Assert.All(Enumerable.Range(0, 3).Select(l => Enumerable.Range(0, masonry.Count).Select(masonry.PlaceOf).First(p => p.Lane == l)), p => Assert.Equal(0, p.Top));
    }

    [Fact]
    public void Every_lane_stays_still_when_a_tile_above_the_view_in_one_of_them_settles()
    {
        var items = Items(60);
        var masonry = Masonry(() => items, m => m.Overscan = 300);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 1000);
        var before = OnScreen(r, masonry);

        r.SetRect(Tile(r, 24), new Rect(0, -200, 200, 180));
        AssertStill(before, OnScreen(r, masonry));
        r.SetRect(Tile(r, 25), new Rect(200, -200, 200, 30));
        AssertStill(before, OnScreen(r, masonry));
    }

    [Fact]
    public void Every_lane_stays_still_when_items_go_in_between_those_in_view()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(60));
        var masonry = Masonry(() => items.Value);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 1000);
        var before = OnScreen(r, masonry);

        // After item 30, the first at the view's top, and before 31 and 32, which are level with it in the other lanes.
        items.Value = [.. items.Value.Take(31), .. Items(1, firstId: 900), .. items.Value.Skip(31)];

        var after = OnScreen(r, masonry);
        Assert.Equal(before["tile 30"], after["tile 30"]);
        Assert.Equal(before["tile 31"], after["tile 31"]);
        Assert.Equal(before["tile 32"], after["tile 32"]);
    }

    [Fact]
    public void The_other_lanes_stay_still_when_the_tile_being_read_leaves_the_list()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(60));
        var masonry = Masonry(() => items.Value);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 1000);
        var before = OnScreen(r, masonry);

        items.Value = [.. Items(3, firstId: 900), .. items.Value.Where(i => i.Id != 30)];

        var after = OnScreen(r, masonry);
        Assert.Equal(before["tile 31"], after["tile 31"]);
        Assert.Equal(before["tile 32"], after["tile 32"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Masonry_corrections_of_less_than_a_pixel_add_up_however_the_browser_rounds_them(bool jumped)
    {
        var items = Items(300);
        var masonry = Masonry(() => items, m => m.Overscan = 400);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        if (jumped)
        {
            masonry.ScrollToIndex(150);
        }

        r.Scroll(Board(r), 0, 5000);

        // Three lines of tiles above the view, each 0.4px taller than estimated. A browser rounds the position it is
        // sent to, and says so in a scroll event when that moved it.
        foreach (var line in new[] { 141, 144, 147 })
        {
            var before = Math.Round(Board(r).ScrollTop);
            Scheduler.Batch(() =>
            {
                for (var index = line; index < line + 3; index++)
                {
                    r.SetRect(Tile(r, index), new Rect(0, 0, 200, 100.4));
                }
            });
            if (Math.Round(Board(r).ScrollTop) != before)
            {
                r.Scroll(Board(r), 0, Math.Round(Board(r).ScrollTop));
            }
        }

        // 1.2px in all; rounded one by one they would come to nothing.
        Assert.Equal(5001, Math.Round(Board(r).ScrollTop));
    }

    // ---- A masonry of any length

    // Not whole pixels, as text seldom is.
    private static double HeightOf(int id) => 80.25 + (id * 7919L % 13 * 20.125);

    // Gives every tile on the page the height it really has, as a browser does, until none reports another one.
    private static void MeasureAll(TestRenderer r, VirtualMasonry<Item> masonry, HashSet<string> done)
    {
        for (var round = 0; round < 20; round++)
        {
            var fresh = masonry.Rendered.Select(i => Tile(r, i)).Where(t => done.Add(t.Text)).ToList();
            if (fresh.Count == 0)
            {
                return;
            }

            Scheduler.Batch(() =>
            {
                foreach (var tile in fresh)
                {
                    r.SetRect(tile, new Rect(0, 0, 200, HeightOf(int.Parse(tile.Text[5..], System.Globalization.CultureInfo.InvariantCulture))));
                }
            });
        }

        Assert.Fail("The tiles on the page kept changing.");
    }

    // Down each lane the tiles on the page follow each other, and together they fill the view.
    private static void AssertFilled(TestRenderer r, VirtualMasonry<Item> masonry)
    {
        var view = Board(r).ScrollTop;
        var places = masonry.Rendered.Select(i => (Id: int.Parse(Tile(r, i).Text[5..], System.Globalization.CultureInfo.InvariantCulture), Place: masonry.PlaceOf(i))).ToList();
        for (var lane = 0; lane < 3; lane++)
        {
            var tiles = places.Where(p => p.Place.Lane == lane).OrderBy(p => p.Place.Top).ToList();
            for (var i = 1; i < tiles.Count; i++)
            {
                Assert.Equal(tiles[i - 1].Place.Top + HeightOf(tiles[i - 1].Id), tiles[i].Place.Top, 6);
                Assert.True(tiles[i].Id > tiles[i - 1].Id);
            }

            Assert.True(tiles[0].Place.Top <= view || tiles[0].Place.Top < 280, $"lane {lane} starts at {tiles[0].Place.Top}, the view at {view}");
            Assert.True(tiles[^1].Place.Top + HeightOf(tiles[^1].Id) >= Math.Min(view + 500, masonry.ContentHeight - 340));
        }
    }

    [Fact]
    public void Measuring_and_scrolling_a_masonry_ask_nothing_of_the_items_far_from_the_view()
    {
        var items = Items(20_000);
        var asked = 0;
        var masonry = Masonry(() => items, m => m.EstimatedSize = _ =>
        {
            asked++;
            return 100;
        });
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 300_000);
        var done = new HashSet<string>();
        asked = 0;

        for (var step = 0; step < 20; step++)
        {
            MeasureAll(r, masonry, done);
            r.Dispatch(Board(r), new DomEvent("wheel"));
            r.Scroll(Board(r), 0, Board(r).ScrollTop + 120);
        }

        Assert.InRange(asked, 0, 500);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30_000)]
    [InlineData(90_000)]
    public void A_masonry_has_no_gaps_and_nothing_moves_on_screen_wherever_it_is_scrolled(double start)
    {
        var items = Items(2000);
        var masonry = Masonry(() => items, m => m.Overscan = 300);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        var done = new HashSet<string>();
        r.Scroll(Board(r), 0, Math.Min(start, masonry.ContentHeight - 500));
        MeasureAll(r, masonry, done);
        AssertFilled(r, masonry);

        for (var step = 0; step < 120; step++)
        {
            // Mostly up, then down again.
            var by = step % 40 < 25 ? -170 : 230;
            r.Dispatch(Board(r), new DomEvent("wheel"));
            r.Scroll(Board(r), 0, Math.Max(0, Math.Min(Board(r).ScrollTop + by, masonry.ContentHeight - 500)));

            // What was on screen and measured before stays where it is while the new tiles report their sizes.
            var before = OnScreen(r, masonry).Where(t => done.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Value);
            MeasureAll(r, masonry, done);
            if (Board(r).ScrollTop > 0)
            {
                AssertStill(before.Where(t => t.Value is > -80 and < 400).ToDictionary(t => t.Key, t => t.Value), OnScreen(r, masonry));
            }

            AssertFilled(r, masonry);
        }
    }

    [Fact]
    public void A_masonry_read_back_from_the_middle_starts_at_the_top()
    {
        var items = Items(300);
        var masonry = Masonry(() => items, m => m.Overscan = 300);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        var done = new HashSet<string>();
        r.Scroll(Board(r), 0, 5000);
        MeasureAll(r, masonry, done);

        for (var step = 0; step < 100 && Board(r).ScrollTop > 0; step++)
        {
            r.Dispatch(Board(r), new DomEvent("wheel"));
            r.Scroll(Board(r), 0, Math.Max(0, Board(r).ScrollTop - 200));
            MeasureAll(r, masonry, done);
        }

        Assert.Equal(0, Board(r).ScrollTop);
        Assert.Contains(0, masonry.Rendered);

        // The view was moved in whole pixels on the way: less than one can be left over.
        Assert.InRange(masonry.Rendered.Min(i => masonry.PlaceOf(i).Top), 0, 0.99);
    }

    [Fact]
    public void A_masonry_dragged_to_its_end_ends_with_its_last_items()
    {
        var items = Items(2000);
        var masonry = Masonry(() => items);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        var done = new HashSet<string>();
        for (var i = 0; i < 10; i++)
        {
            r.Scroll(Board(r), 0, masonry.ContentHeight - 500);
            MeasureAll(r, masonry, done);
        }

        Assert.Contains(1999, masonry.Rendered);
        Assert.Equal(masonry.ContentHeight, masonry.Rendered.Max(i => masonry.PlaceOf(i).Top + HeightOf(i)), 6);
        Assert.Equal(masonry.ContentHeight - 500, Board(r).ScrollTop, 6);
    }

    private static double TopIn(TestElement tile) =>
        double.Parse(tile.GetAttribute("style")!.Split(";top:")[1].Split("px")[0], System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void A_focused_tile_scrolled_far_away_stays_on_the_page_also_when_the_lanes_change()
    {
        var items = Items(2000);
        var masonry = Masonry(() => items, m =>
        {
            m.Lanes = 0;
            m.MinLaneWidth = 200;
        });
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Focus(Tile(r, 4));

        r.Scroll(Board(r), 0, 30_000);
        Assert.Contains(4, masonry.Rendered);
        Assert.InRange(TopIn(Tile(r, 4)), 100, 200);

        r.SetRect(Board(r), new Rect(0, 0, 400, 500));
        Assert.Equal(2, masonry.LaneCount);
        Assert.InRange(TopIn(Tile(r, 4)), 200, 300);

        // Back at the start it is in its place again, level with its neighbour.
        r.Scroll(Board(r), 0, 0);
        Assert.Equal(masonry.PlaceOf(4).Top, masonry.PlaceOf(5).Top);
    }

    [Fact]
    public void A_tile_on_screen_that_moves_far_away_in_the_list_leaves_the_others_where_they_are()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(5000));
        var asked = 0;
        var masonry = Masonry(() => items.Value, m => m.EstimatedSize = _ =>
        {
            asked++;
            return 100;
        });
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 1000);
        var before = OnScreen(r, masonry);
        asked = 0;

        // Tile 31 was at the view's top in the middle lane; now it is the last of the list.
        items.Value = [.. items.Value.Where(i => i.Id != 31), new Item(31)];

        var after = OnScreen(r, masonry);
        Assert.Equal(before["tile 30"], after["tile 30"]);
        Assert.Equal(before["tile 32"], after["tile 32"]);
        Assert.DoesNotContain("tile 31", after.Keys);
        Assert.InRange(masonry.Rendered.Count, 15, 21);
    }

    [Fact]
    public void A_lane_that_ends_above_the_view_stays_as_it_is_too()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(3, firstId: 100));
        var masonry = Masonry(() => items.Value, m => m.EstimatedSize = i => i.Id == 100 ? 3000 : 200);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 1000);

        items.Value = [.. Items(3), .. items.Value];

        // The tile being read is 1000px in, as before, and the lanes beside it still end 800px above the view.
        var view = Board(r).ScrollTop;
        Assert.Equal((0, view - 1000), masonry.PlaceOf(3));
        Assert.Equal(view - 1000, masonry.PlaceOf(4).Top);
        Assert.Equal(view - 1000, masonry.PlaceOf(5).Top);
        Assert.Equal(0, Enumerable.Range(0, 6).Min(i => masonry.PlaceOf(i).Top));
    }

    [Fact]
    public void A_jump_still_settling_goes_back_to_its_item_after_a_scroll_that_was_no_input()
    {
        var items = Items(3000);
        var masonry = Masonry(() => items);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        masonry.ScrollToIndex(150);

        r.Scroll(Board(r), 0, 60_000);
        Assert.DoesNotContain(150, masonry.Rendered);
        r.SetRect(Tile(r, masonry.Rendered[0]), new Rect(0, 0, 200, 130));

        Assert.Equal(masonry.PlaceOf(150).Top, Board(r).ScrollTop);
        Assert.Contains(150, masonry.Rendered);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void What_is_on_screen_stays_there_whatever_is_added_or_removed_around_it(int seed)
    {
        var random = new Random(seed);
        var items = new Signal<IReadOnlyList<Item>>(Items(600));
        var masonry = Masonry(() => items.Value, m => m.Overscan = 300);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 8000);
        var done = new HashSet<string>();
        MeasureAll(r, masonry, done);
        var next = 10_000;

        for (var step = 0; step < 60; step++)
        {
            if (step % 3 == 0)
            {
                r.Dispatch(Board(r), new DomEvent("wheel"));
                r.Scroll(Board(r), 0, Math.Max(2000, Board(r).ScrollTop + random.Next(-400, 400)));
                MeasureAll(r, masonry, done);
            }

            var before = OnScreen(r, masonry);
            var shown = masonry.Rendered;
            var list = items.Value.ToList();
            var above = random.Next(0, shown[0]);
            var below = random.Next(shown[^1] + 1, list.Count);
            var count = random.Next(1, 9);
            list.InsertRange(below, Items(count, next));
            list.RemoveAt(above);
            list.InsertRange(random.Next(0, above), Items(random.Next(1, 9), next + 100));
            next += 1000;

            items.Value = list;
            AssertStill(before, OnScreen(r, masonry));
            MeasureAll(r, masonry, done);
            AssertStill(before, OnScreen(r, masonry));
        }
    }

    [Fact]
    public void Going_to_an_edge_of_a_masonry_holds_it_there_as_items_come_and_settle()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(300, firstId: 1000));
        var masonry = Masonry(() => items.Value, m => m.Overscan = 300);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        var done = new HashSet<string>();
        r.Dispatch(Board(r), new DomEvent("wheel"));
        r.Scroll(Board(r), 0, 4000);
        MeasureAll(r, masonry, done);

        masonry.AnchorMode = VirtualAnchorMode.End;
        masonry.ScrollToIndex(299);
        MeasureAll(r, masonry, done);
        Assert.Equal(masonry.ContentHeight - 500, Board(r).ScrollTop, 6);

        items.Value = [.. items.Value, .. Items(60, firstId: 2000)];
        MeasureAll(r, masonry, done);
        Assert.Contains(359, masonry.Rendered);
        Assert.Equal(masonry.ContentHeight - 500, Board(r).ScrollTop, 6);

        masonry.AnchorMode = VirtualAnchorMode.Start;
        masonry.ScrollToIndex(0);
        MeasureAll(r, masonry, done);
        Assert.Equal(0, Board(r).ScrollTop);

        items.Value = [.. Items(60), .. items.Value];
        MeasureAll(r, masonry, done);
        Assert.Equal(0, Board(r).ScrollTop);
        Assert.Equal("tile 0", Tile(r, 0).Text);
    }

    [Fact]
    public void A_masonry_held_at_its_end_follows_many_new_items()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(300));
        var masonry = Masonry(() => items.Value, m => m.AnchorMode = VirtualAnchorMode.End);
        using var r = TestRenderer.Render(masonry);
        r.SetRect(Board(r), new Rect(0, 0, 600, 500));
        r.Scroll(Board(r), 0, 9500);
        Assert.Contains(299, masonry.Rendered);

        items.Value = Items(3000);

        Assert.Contains(2999, masonry.Rendered);
        Assert.Equal(masonry.ContentHeight - 500, Board(r).ScrollTop);
    }
}
