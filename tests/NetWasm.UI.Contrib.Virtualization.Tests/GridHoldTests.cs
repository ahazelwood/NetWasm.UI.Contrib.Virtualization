using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>
/// A grid whose items move to other lines when some are added or removed before them: the item being read keeps its
/// height on the screen, and a cell that had focus still has it.
/// </summary>
public class GridHoldTests
{
    public sealed record Item(int Id);

    private const int Columns = 4;
    private const double LineSize = 100;

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static (TestRenderer R, TestElement Scroller, VirtualGrid<Item> Grid) Render(Signal<IReadOnlyList<Item>> items)
    {
        var grid = new VirtualGrid<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            Columns = Columns,
            EstimatedLineSize = LineSize,
            Overscan = 0,
            Cell = new Slot<Item>(i => Span("cell " + i.Id)),
        };
        var r = TestRenderer.Render(grid);
        var scroller = r.Find("[data-virtual-list]");
        r.SetRect(scroller, new Rect(0, 0, 800, 500));
        return (r, scroller, grid);
    }

    private static TestElement Cell(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    // What the list measures: its row, around the line that holds the cells.
    private static TestElement Line(TestRenderer r, int index) => Cell(r, index).Parent!.Parent!;

    // How far below the view's top the line of the item with this id is.
    private static double PlaceInView(TestElement scroller, IReadOnlyList<Item> items, int id) =>
        (items.TakeWhile(i => i.Id != id).Count() / Columns * LineSize) - scroller.ScrollTop;

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(13)]
    public void Items_added_before_the_view_keep_the_item_read_at_its_height_whatever_their_number(int added)
    {
        const int read = 1040;
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 1000));
        var (r, scroller, _) = Render(items);
        using var renderer = r;
        r.Scroll(scroller, 0, 1030);
        Assert.Equal(-30, PlaceInView(scroller, items.Value, read));

        // Several appends, then prepends one after another: the same item each time, not whichever heads its line.
        for (var i = 0; i < 3; i++)
        {
            items.Value = [.. items.Value, .. Items(added, firstId: 5000 + (i * 100))];
            Assert.Equal(-30, PlaceInView(scroller, items.Value, read));
        }

        for (var i = 0; i < 4; i++)
        {
            items.Value = [.. Items(added, firstId: 9000 + (i * 100)), .. items.Value];
            Assert.Equal(-30, PlaceInView(scroller, items.Value, read));
        }
    }

    [Fact]
    public void A_line_measured_after_a_change_leaves_the_item_held_in_it_where_it_is()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 1000));
        var (r, scroller, _) = Render(items);
        using var renderer = r;
        r.Scroll(scroller, 0, 1030);
        items.Value = [.. Items(1, firstId: 9000), .. items.Value];
        Assert.Equal(1030, scroller.ScrollTop);

        // Item 1040 heads no line now: the line it is in is a new one, taller or shorter than estimated.
        r.SetRect(Line(r, 40), new Rect(0, 0, 800, 80));

        Assert.Equal(1030, scroller.ScrollTop);
    }

    [Fact]
    public void An_item_with_only_its_end_in_view_is_held_when_its_new_line_is_taller_than_estimated()
    {
        const double taller = LineSize + 20;
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 1000));
        var grid = new VirtualGrid<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            Columns = Columns,
            EstimatedLineSize = LineSize,
            Overscan = 200,
            Cell = new Slot<Item>(i => Span("cell " + i.Id)),
        };
        using var r = TestRenderer.Render(grid);
        var scroller = r.Find("[data-virtual-list]");
        r.SetRect(scroller, new Rect(0, 0, 800, 500));

        // The line of item 1040 has its last 10 pixels in view.
        r.Scroll(scroller, 0, 1000);
        r.SetRect(Line(r, 40), new Rect(0, 0, 800, taller));
        r.Scroll(scroller, 0, 1110);

        // Its new line starts one line further down, and by its estimate ends above the view.
        items.Value = [.. Items(5, firstId: 9000), .. items.Value];
        Assert.Equal(1210, scroller.ScrollTop);

        // The browser says that the list scrolled, and then measures the line.
        r.Scroll(scroller, 0, 1210);
        r.SetRect(Line(r, 45), new Rect(0, 0, 800, taller));

        Assert.Equal(1210, scroller.ScrollTop);
    }

    [Fact]
    public void After_the_users_input_the_line_then_at_the_top_is_held()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000, firstId: 1000));
        var (r, scroller, _) = Render(items);
        using var renderer = r;
        r.Scroll(scroller, 0, 1000);
        items.Value = [.. Items(6), .. items.Value];

        r.Dispatch(scroller, new DomEvent("wheel"));
        r.Scroll(scroller, 0, 2000);
        var read = items.Value[20 * Columns].Id;
        items.Value = [.. Items(6, firstId: 100), .. items.Value];

        Assert.Equal(0, PlaceInView(scroller, items.Value, read));
    }

    [Fact]
    public void Items_removed_before_the_view_and_the_item_read_itself_leave_the_next_one_in_its_place()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, scroller, _) = Render(items);
        using var renderer = r;
        r.Scroll(scroller, 0, 1000);

        // Items 0 to 4 and the whole line at the top (40 to 43) go; line 11, headed by item 44, was 100px down.
        items.Value = [.. items.Value.Where(i => i.Id is not (< 5 or >= 40 and < 44))];
        Assert.Equal(LineSize, PlaceInView(scroller, items.Value, 44));

        // All of them go: the view stays inside the grid.
        items.Value = Items(3, firstId: 7000);
        Assert.Equal(0, scroller.ScrollTop);
    }

    [Fact]
    public void A_focused_cell_keeps_focus_and_its_keys_when_items_are_added_before_it()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, scroller, _) = Render(items);
        using var renderer = r;
        r.Scroll(scroller, 0, 1000);
        r.Focus(Cell(r, 45));

        items.Value = [.. Items(6, firstId: 5000), .. items.Value];

        Assert.Equal("cell 45", r.Focused?.Text);
        Assert.Equal("51", r.Focused?.GetAttribute("data-index"));
        r.KeyDown(r.Focused!, "PageDown");
        Assert.Equal("cell 46", r.Focused?.Text);
    }

    [Fact]
    public void A_focused_cell_scrolled_out_of_view_keeps_focus_when_items_are_added_before_it()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, scroller, _) = Render(items);
        using var renderer = r;
        r.Focus(Cell(r, 5));
        r.Scroll(scroller, 0, 10_000);

        items.Value = [.. Items(6, firstId: 5000), .. items.Value];

        Assert.Equal("cell 5", r.Focused?.Text);
        Assert.NotEqual(0, scroller.ScrollTop);
    }

    [Fact]
    public void A_grid_takes_no_focus_once_it_left()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, _, _) = Render(items);
        using var renderer = r;
        var cell = Cell(r, 5);
        r.Focus(cell);
        r.Dispatch(cell, new DomEvent("focusout"));

        items.Value = [.. Items(6, firstId: 5000), .. items.Value];

        Assert.NotEqual("cell 5", r.Focused?.Text);
    }

    [Fact]
    public void A_removed_item_that_had_focus_doesnt_take_it_from_elsewhere_when_it_comes_back()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        using var r = TestRenderer.Render(new Page(items));
        r.SetRect(r.Find("[data-virtual-list]"), new Rect(0, 0, 800, 500));
        r.Focus(Cell(r, 5));

        items.Value = [.. items.Value.Where(i => i.Id != 5)];
        r.Focus(r.Find("button"));
        items.Value = Items(1000);

        Assert.Equal("cell 5", Cell(r, 5).Text);
        Assert.Equal("elsewhere", r.Focused?.Text);
    }

    private sealed class Page(Signal<IReadOnlyList<Item>> items) : Component
    {
        protected override Node Build() => Div(
            Button("elsewhere"),
            new VirtualGrid<Item>
            {
                Items = () => items.Value,
                Key = i => i.Id,
                Columns = Columns,
                EstimatedLineSize = LineSize,
                Cell = new Slot<Item>(i => Span("cell " + i.Id)),
            });
    }

    [Fact]
    public void Focus_moving_inside_a_cell_still_follows_its_item()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var (r, _, _) = Render(items);
        using var renderer = r;
        var cell = Cell(r, 5);
        r.Focus(cell);
        r.Dispatch(cell, new DomEvent("focusout") { RelatedInside = true });

        items.Value = [.. Items(6, firstId: 5000), .. items.Value];

        Assert.Equal("cell 5", r.Focused?.Text);
    }
}
