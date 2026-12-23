using System.Collections;
using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtual.Tests;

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
