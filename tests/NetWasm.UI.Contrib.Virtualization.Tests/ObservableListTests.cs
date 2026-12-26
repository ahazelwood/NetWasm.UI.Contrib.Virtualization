using System.Collections;
using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

// Lists that track their own reads, as an observable list kept in a model does: Items returns the same list every time
// and reads nothing reactive itself, so only the list's own reads can tell the view it changed.
public class ObservableListTests
{
    public sealed record Item(int Id);

    /// <summary>A list whose reads track one version signal and whose writes bump it: an observable list in small.</summary>
    private sealed class TrackedList : IReadOnlyList<Item>
    {
        private readonly List<Item> items;
        private readonly Signal<int> version = new(0);

        public TrackedList(int count) => items = Enumerable.Range(0, count).Select(i => new Item(i)).ToList();

        public int Count
        {
            get
            {
                _ = version.Value;
                return items.Count;
            }
        }

        public Item this[int index]
        {
            get
            {
                _ = version.Value;
                return items[index];
            }
        }

        public void Insert(int index, Item item)
        {
            items.Insert(index, item);
            version.Value++;
        }

        public void Add(Item item)
        {
            items.Add(item);
            version.Value++;
        }

        public void RemoveRange(int index, int count)
        {
            items.RemoveRange(index, count);
            version.Value++;
        }

        public IEnumerator<Item> GetEnumerator()
        {
            _ = version.Value;
            return items.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void A_list_changed_in_place_updates_the_view_and_keeps_the_place()
    {
        var model = new TrackedList(200);
        var list = new VirtualList<Item>
        {
            Items = () => model,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 0,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 1000);

        model.Add(new Item(1000));
        Assert.Equal(201, list.Count);

        // Added above the view: the item read (index 10 at 1000) stays where it was, one row further down.
        model.Insert(0, new Item(2000));
        Assert.Equal(202, list.Count);
        Assert.Equal(1000 + 100, feed.ScrollTop);
    }

    // In an event handler the view takes in a change after the handler. Until then it is the list from before, whole:
    // its count, and which indexes a jump takes, must not come from the list that has already changed.
    [Fact]
    public void Until_a_change_in_place_is_rendered_the_view_has_the_list_from_before()
    {
        var model = new TrackedList(200);
        var list = new VirtualList<Item>
        {
            Items = () => model,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            InitialViewport = 500,
            Overscan = 0,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        Scheduler.Batch(() =>
        {
            model.Add(new Item(1000));
            Assert.Equal(200, list.Count);
            Assert.Throws<ArgumentOutOfRangeException>(() => list.ScrollToIndex(200));

            // The way to jump to it: once the change is rendered.
            Scheduler.AfterFlush(() => list.ScrollToIndex(200, ScrollAlign.End));
        });

        Assert.Equal(201, list.Count);
        Assert.Equal((201 * 100) - 500, feed.ScrollTop);
        Assert.Contains("item 1000", feed.Text);
    }

    [Fact]
    public void A_jump_right_after_items_were_removed_in_place_does_not_read_past_the_end()
    {
        var model = new TrackedList(200);
        var list = new VirtualList<Item>
        {
            Items = () => model,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            InitialViewport = 500,
            Overscan = 0,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        Scheduler.Batch(() =>
        {
            model.RemoveRange(50, 150);
            list.ScrollToIndex(120);
        });

        // Item 120 is gone: the view is at the end of what is left.
        Assert.Equal(50, list.Count);
        Assert.Equal((50 * 100) - 500, feed.ScrollTop);
        Assert.Contains("item 49", feed.Text);
    }

    [Fact]
    public void A_masonry_jump_right_after_items_were_removed_in_place_does_not_read_past_the_end()
    {
        var model = new TrackedList(300);
        var masonry = new VirtualMasonry<Item>
        {
            Items = () => model,
            Key = i => i.Id,
            Lanes = 3,
            InitialWidth = 600,
            InitialViewport = 500,
            EstimatedSize = _ => 100,
            Item = new Slot<Item>(i => Span("tile " + i.Id)),
        };
        using var r = TestRenderer.Render(masonry);

        Scheduler.Batch(() =>
        {
            model.RemoveRange(30, 270);
            Assert.Equal(300, masonry.Count);
            masonry.ScrollToIndex(250);
        });

        Assert.Equal(30, masonry.Count);
        Assert.Contains(29, masonry.Rendered);

        Scheduler.Batch(() =>
        {
            model.Add(new Item(1000));
            Assert.Throws<ArgumentOutOfRangeException>(() => masonry.ScrollToIndex(30));
        });
        Assert.Equal(31, masonry.Count);
    }

    [Fact]
    public void A_grid_over_a_list_changed_in_place_updates_also_right_before_a_jump()
    {
        var model = new TrackedList(100);
        var grid = new VirtualGrid<Item>
        {
            Items = () => model,
            Key = i => i.Id,
            Columns = 4,
            EstimatedLineSize = 100,
            InitialViewport = 500,
            Cell = new Slot<Item>(i => Span("cell " + i.Id + ".")),
        };
        using var r = TestRenderer.Render(grid);

        Scheduler.Batch(() =>
        {
            model.RemoveRange(10, 90);
            grid.ScrollToIndex(80);
        });

        Assert.Equal(new ItemRange(0, 9), grid.Window);
        Assert.Contains("cell 9.", r.Find("[data-virtual-list]").Text);

        model.Insert(0, new Item(2000));
        Assert.Equal(new ItemRange(0, 10), grid.Window);
        Assert.Contains("cell 2000.", r.Find("[data-virtual-list]").Text);
    }

    [Fact]
    public void A_masonry_over_a_list_changed_in_place_updates()
    {
        var model = new TrackedList(30);
        var masonry = new VirtualMasonry<Item>
        {
            Items = () => model,
            Key = i => i.Id,
            Lanes = 3,
            InitialWidth = 600,
            InitialViewport = 500,
            DefaultSize = 100,
            Item = new Slot<Item>(i => Span("tile " + i.Id)),
        };
        using var r = TestRenderer.Render(masonry);

        model.Add(new Item(1000));
        Assert.Equal(31, masonry.Count);

        // The board is laid out and drawn again: 31 items in 3 lanes of 100 px tiles, no gap, put the new one at the
        // top of the first lane's 11th row (1000), inside what renders (the 500 px view and 600 px of overscan).
        Assert.Equal(31, masonry.Rendered.Count);
        Assert.Equal((0, 10 * 100.0), masonry.PlaceOf(30));
    }
}
