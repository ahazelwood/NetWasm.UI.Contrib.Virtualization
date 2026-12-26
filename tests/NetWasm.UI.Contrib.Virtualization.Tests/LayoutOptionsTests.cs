using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>Gap, scroll padding, horizontal lists and sticky group headers.</summary>
public class LayoutOptionsTests
{
    public sealed record Item(int Id);

    private static List<Item> Items(int count, int firstId = 0) => Enumerable.Range(firstId, count).Select(i => new Item(i)).ToList();

    private static VirtualList<Item> List(Func<IReadOnlyList<Item>> items, Action<VirtualList<Item>>? configure = null)
    {
        var list = new VirtualList<Item>
        {
            Items = items,
            Key = i => i.Id,
            EstimatedSize = _ => 100,
            Overscan = 200,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        configure?.Invoke(list);
        return list;
    }

    private static TestElement Scroller(TestRenderer r) => r.Find("[data-virtual-list]");

    private static TestElement Row(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    private static int[] Indexes(TestRenderer r) =>
        r.FindAll("article[data-index]").Select(a => int.Parse(a.GetAttribute("data-index")!)).ToArray();

    [Fact]
    public void The_first_row_keeps_its_place_when_rows_before_it_give_it_a_gap()
    {
        var items = new Signal<IReadOnlyList<Item>>(Items(1000));
        var list = List(() => items.Value, l => l.Gap = 8);
        using var r = TestRenderer.Render(list);
        var scroller = r.Find("[data-virtual-list]");
        r.SetRect(scroller, new Rect(0, 0, 400, 500));

        items.Value = [.. Items(1010).Skip(1000), .. items.Value];

        // Ten rows and the gaps after them: the last of those is the one above what was the first row.
        Assert.Equal(10 * (100 + 8), scroller.ScrollTop);
    }

    [Fact]
    public void Gap_is_a_margin_before_every_row_but_the_first_and_counts_in_the_sizes()
    {
        var items = Items(100);
        var list = List(() => items, l => l.Gap = 8);
        using var r = TestRenderer.Render(list);

        Assert.Null(Row(r, 0).GetAttribute("style"));
        Assert.Equal("margin-top:8px", Row(r, 1).GetAttribute("style"));
        Assert.Equal(100, list.Sizes.SizeAt(0));
        Assert.Equal(108, list.Sizes.SizeAt(1));
        Assert.Equal((100 * 100) + (99 * 8), list.Sizes.Total);

        // Measured by its border box, without the margin: the gap is added to it.
        r.SetRect(Row(r, 3), new Rect(0, 0, 400, 50));
        Assert.Equal(58, list.Sizes.SizeAt(3));

        // A row that becomes the first loses its gap.
        items = items.Skip(1).ToList();
        list.Refresh();
        Assert.Equal(100, list.Sizes.SizeAt(0));
        Assert.Null(Row(r, 0).GetAttribute("style"));
    }

    [Fact]
    public void A_table_has_no_gap_or_group_headers()
    {
        var items = Items(10);
        Assert.Throws<InvalidOperationException>(() => TestRenderer.Render(List(() => items, l =>
        {
            l.Layout = VirtualLayout.Table;
            l.Gap = 4;
        })));
        Assert.Throws<InvalidOperationException>(() => TestRenderer.Render(List(() => items, l =>
        {
            l.Layout = VirtualLayout.Table;
            l.IsGroupHeader = i => i.Id == 0;
        })));
    }

    [Theory]
    [InlineData(ScrollAlign.Start)]
    [InlineData(ScrollAlign.Center)]
    [InlineData(ScrollAlign.End)]
    public void Scroll_padding_keeps_the_covered_parts_of_the_view_clear(ScrollAlign align)
    {
        var items = Items(1000);
        var list = List(() => items, l =>
        {
            l.ScrollPaddingStart = 40;
            l.ScrollPaddingEnd = 60;
        });
        using var r = TestRenderer.Render(list);
        r.SetRect(Scroller(r), new Rect(0, 0, 400, 500));

        list.ScrollToIndex(50, align);

        // The view is 500px, of which the part between the paddings is clear: the item is aligned in that part, the
        // way CSS scroll-padding does it.
        const double view = 500, padStart = 40, padEnd = 60, itemTop = 50 * 100, itemSize = 100;
        const double clear = view - padStart - padEnd;
        var expected = align switch
        {
            ScrollAlign.Start => itemTop - padStart,
            ScrollAlign.Center => itemTop - ((clear - itemSize) / 2) - padStart,
            _ => itemTop + itemSize - clear - padStart,
        };
        Assert.Equal(expected, Scroller(r).ScrollTop);
    }

    [Fact]
    public void Scroll_padding_doesnt_scroll_above_the_start()
    {
        var items = Items(1000);
        var list = List(() => items, l => l.ScrollPaddingStart = 40);
        using var r = TestRenderer.Render(list);
        r.SetRect(Scroller(r), new Rect(0, 0, 400, 500));
        r.Scroll(Scroller(r), 0, 3000);

        list.ScrollToIndex(0, ScrollAlign.Center);

        Assert.Equal(0, Scroller(r).ScrollTop);
    }

    [Fact]
    public void A_horizontal_list_scrolls_sideways_and_measures_widths()
    {
        var items = Items(10_000);
        var list = List(() => items, l => l.Orientation = VirtualOrientation.Horizontal);
        using var r = TestRenderer.Render(list);
        var strip = Scroller(r);
        Assert.Contains("overflow-x:auto", strip.GetAttribute("style"));
        Assert.Contains("display:flex", strip.GetAttribute("style"));
        Assert.Equal("flex:none", Row(r, 0).GetAttribute("style"));

        // 500px wide, 200px high: the width is the viewport.
        r.SetRect(strip, new Rect(0, 0, 500, 200));
        r.Scroll(strip, 5000, 0);
        Assert.Equal(Enumerable.Range(48, 10), Indexes(r));
        Assert.Equal("width:4800px;flex:none", r.Find("[data-spacer=top]").GetAttribute("style"));

        // Card 49 is left of the view and grows 80px wider: the view moves right by as much.
        r.SetRect(Row(r, 49), new Rect(-60, 0, 180, 200));
        Assert.Equal(180, list.Sizes.SizeAt(49));
        Assert.Equal(5080, strip.ScrollLeft);
        Assert.Equal(0, strip.ScrollTop);

        list.ScrollToIndex(200);
        Assert.Equal(20_080, strip.ScrollLeft);
    }

    [Fact]
    public void A_right_to_left_horizontal_list_reads_and_writes_scrollLeft_from_its_start_at_the_right()
    {
        var items = Items(10_000);
        var list = List(() => items, l => l.Orientation = VirtualOrientation.Horizontal);
        using var r = TestRenderer.Render(list);
        var strip = Scroller(r);

        // direction: rtl: the first item, the top spacer, sits at the strip's right edge.
        r.SetRect(r.Find("[data-spacer=top]"), new Rect(500, 0, 0, 200));
        r.SetRect(strip, new Rect(0, 0, 500, 200));

        // scrollLeft runs negative toward the end: -5000 is as far along as 5000 in a left-to-right strip.
        r.Scroll(strip, -5000, 0);
        Assert.Equal(Enumerable.Range(48, 10), Indexes(r));

        list.ScrollToIndex(200);
        Assert.Equal(-20_000, strip.ScrollLeft);
    }

    [Fact]
    public void A_jump_goes_the_right_way_after_the_page_changed_its_reading_direction()
    {
        var items = Items(10_000);
        var list = List(() => items, l => l.Orientation = VirtualOrientation.Horizontal);
        using var r = TestRenderer.Render(list);
        var strip = Scroller(r);
        r.SetRect(strip, new Rect(0, 0, 500, 200));
        r.SetRect(r.Find("[data-spacer=top]"), new Rect(0, 0, 0, 200));
        r.SetRect(r.Find("[data-spacer=bottom]"), new Rect(1000, 0, 999_000, 200));
        list.ScrollToIndex(200);
        Assert.Equal(20_000, strip.ScrollLeft);

        // dir="rtl" on an open page: the list keeps its size, so nothing but the places of its content tells it.
        r.SetRect(r.Find("[data-spacer=top]"), new Rect(-19_500, 0, 20_000, 200));
        r.SetRect(r.Find("[data-spacer=bottom]"), new Rect(-999_500, 0, 979_000, 200));
        list.ScrollToIndex(300);
        Assert.Equal(-30_000, strip.ScrollLeft);

        // And back again.
        r.SetRect(r.Find("[data-spacer=top]"), new Rect(0, 0, 30_000, 200));
        r.SetRect(r.Find("[data-spacer=bottom]"), new Rect(31_000, 0, 969_000, 200));
        list.ScrollToIndex(400);
        Assert.Equal(40_000, strip.ScrollLeft);
    }

    [Fact]
    public void A_negative_scrollLeft_says_the_list_reads_right_to_left_when_no_layout_did()
    {
        var items = Items(10_000);
        var list = List(() => items, l => l.Orientation = VirtualOrientation.Horizontal);
        using var r = TestRenderer.Render(list);
        var strip = Scroller(r);
        r.SetRect(strip, new Rect(0, 0, 500, 200));

        r.Scroll(strip, -5000, 0);
        Assert.Equal(Enumerable.Range(48, 10), Indexes(r));

        // Card 49 is before the view and grows 80px: the view moves 80px further along, leftward here.
        r.SetRect(Row(r, 49), new Rect(-60, 0, 180, 200));
        Assert.Equal(-5080, strip.ScrollLeft);

        // A scroll back to the start (0) doesn't say which way it reads, so it stays right to left.
        r.Scroll(strip, 0, 0);
        list.ScrollToIndex(10);
        Assert.True(strip.ScrollLeft < 0);
    }

    [Fact]
    public void A_horizontal_list_with_gap_and_a_header_measured_by_width()
    {
        var items = Items(100);
        var list = List(() => items, l =>
        {
            l.Orientation = VirtualOrientation.Horizontal;
            l.Gap = 10;
            l.Header = new Slot(() => Span("start"));
        });
        using var r = TestRenderer.Render(list);
        var strip = Scroller(r);
        r.SetRect(strip, new Rect(0, 0, 500, 200));
        r.SetRect(r.Find("[data-header]"), new Rect(0, 0, 60, 200));

        Assert.Equal("flex:none;margin-inline-start:10px", Row(r, 1).GetAttribute("style"));
        // Card 10 starts after card 0 (100px) and nine cards with their gaps (110px each), past the 60px header.
        list.ScrollToIndex(10);
        Assert.Equal(100 + (9 * 110) + 60, strip.ScrollLeft);
        list.ScrollToIndex(0);
        Assert.Equal(0, strip.ScrollLeft);
    }

    [Fact]
    public void A_horizontal_list_cant_be_a_table_or_scroll_with_the_page()
    {
        var items = Items(10);
        Assert.Throws<InvalidOperationException>(() => TestRenderer.Render(List(() => items, l =>
        {
            l.Orientation = VirtualOrientation.Horizontal;
            l.Layout = VirtualLayout.Table;
        })));
        Assert.Throws<InvalidOperationException>(() => TestRenderer.Render(List(() => items, l =>
        {
            l.Orientation = VirtualOrientation.Horizontal;
            l.ScrollsWithPage = true;
        })));
    }

    [Fact]
    public void Group_headers_stick_and_a_copy_stands_in_once_their_row_is_above_the_window()
    {
        var items = Items(1000);
        var list = List(() => items, l => l.IsGroupHeader = i => i.Id % 10 == 0);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        Assert.Equal("position:sticky;z-index:1;top:0px", Row(r, 0).GetAttribute("style"));
        Assert.Null(Row(r, 1).GetAttribute("style"));
        Assert.Empty(r.FindAll("[data-pinned-header]"));

        // Item 50 heads the group in view and is rendered itself: no copy.
        r.Scroll(feed, 0, 5050);
        Assert.Empty(r.FindAll("[data-pinned-header]"));

        // The window starts at 53 now; header 50 is above it, so its copy sticks.
        r.Scroll(feed, 0, 5550);
        var pinned = r.Find("[data-pinned-header]");
        Assert.Equal("item 50", pinned.Text);
        Assert.Equal("true", pinned.GetAttribute("aria-hidden"));
        Assert.NotNull(pinned.GetAttribute("inert"));
        Assert.Equal("position:sticky;z-index:1;height:0;overflow:visible;top:0px", pinned.GetAttribute("style"));

        // The next group: its header's copy replaces the last one's.
        r.Scroll(feed, 0, 6550);
        Assert.Equal("item 60", r.Find("[data-pinned-header]").Text);
        Assert.Single(r.FindAll("[data-pinned-header]"));

        // Back to the top: no copy.
        r.Scroll(feed, 0, 0);
        Assert.Empty(r.FindAll("[data-pinned-header]"));
    }

    [Fact]
    public void Group_headers_stick_below_StickyOffset_and_items_before_the_first_header_have_none()
    {
        var items = Items(1000);
        var list = List(() => items, l =>
        {
            l.IsGroupHeader = i => i.Id >= 20 && i.Id % 20 == 0;
            l.StickyOffset = 30;
        });
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        r.Scroll(feed, 0, 1000);
        Assert.Empty(r.FindAll("[data-pinned-header]"));

        r.Scroll(feed, 0, 3700);
        Assert.Equal("item 20", r.Find("[data-pinned-header]").Text);
        Assert.EndsWith("top:30px", r.Find("[data-pinned-header]").GetAttribute("style"));
        Assert.Equal("position:sticky;z-index:1;top:30px", Row(r, 40).GetAttribute("style"));
    }

    [Fact]
    public void A_horizontal_list_pins_its_group_headers_at_the_left()
    {
        var items = Items(1000);
        var list = List(() => items, l =>
        {
            l.Orientation = VirtualOrientation.Horizontal;
            l.IsGroupHeader = i => i.Id % 10 == 0;
        });
        using var r = TestRenderer.Render(list);
        var strip = Scroller(r);
        r.SetRect(strip, new Rect(0, 0, 500, 200));

        Assert.Equal("flex:none;position:sticky;z-index:1;inset-inline-start:0px", Row(r, 0).GetAttribute("style"));
        r.Scroll(strip, 5550, 0);
        Assert.Equal("position:sticky;z-index:1;width:0;flex:none;overflow:visible;inset-inline-start:0px", r.Find("[data-pinned-header]").GetAttribute("style"));
    }

    [Fact]
    public void Group_headers_of_paged_data_are_known_as_their_pages_load()
    {
        ItemsProvider<Item> provider = (start, count, _) =>
            Task.FromResult(new ItemsPage<Item>(Items(Math.Min(count, 1000 - start), start), 1000));
        var list = new VirtualList<Item>
        {
            ItemsProvider = provider,
            PageSize = 50,
            DefaultSize = 100,
            Overscan = 200,
            IsGroupHeader = i => i.Id % 100 == 0,
            Row = new Slot<Item>(i => P("item " + i.Id)),
        };
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        // Header 100 is known once its page has loaded.
        r.Scroll(feed, 0, 10_500);
        r.Scroll(feed, 0, 15_500);
        Assert.Equal("item 100", r.Find("[data-pinned-header]").Text);

        // A refresh forgets what the old pages said; the pages around the view don't hold a header.
        list.Refresh();
        Assert.Empty(r.FindAll("[data-pinned-header]"));
    }

    [Fact]
    public void Held_at_the_end_the_footer_stays_in_view()
    {
        // Found in the demo: with a footer, a list held at the end stopped the footer's height short of the end.
        var items = new Signal<IReadOnlyList<Item>>(Items(100));
        var list = List(() => items.Value, l =>
        {
            l.AnchorMode = VirtualAnchorMode.End;
            l.Footer = new Slot(() => P("the end"));
        });
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.SetRect(r.Find("[data-footer]"), new Rect(0, 0, 400, 40));

        const double footer = 40, view = 500;
        Assert.Equal((100 * 100) + footer - view, feed.ScrollTop);
        Assert.True(list.IsAtEnd);

        items.Value = [.. items.Value, .. Items(5, firstId: 100)];
        Assert.Equal((105 * 100) + footer - view, feed.ScrollTop);
        Assert.True(list.IsAtEnd);
    }

    [Fact]
    public void Sizes_of_items_that_left_are_forgotten_once_they_far_outnumber_the_list()
    {
        // Sizes are kept for items that may come back, but a list that shrank a lot keeps only what is still in it:
        // an item still there keeps its measured size, one that comes back after being forgotten starts at its estimate.
        var items = new Signal<IReadOnlyList<Item>>(Items(200));
        var list = List(() => items.Value, l => l.Overscan = 0);
        using var r = TestRenderer.Render(list);
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        // Forgetting starts past 2 × count + 64 kept sizes: measure well over 68, so shrinking to 2 forgets.
        for (var top = 0; top < 200 * 150; top += 500)
        {
            r.Scroll(feed, 0, list.Sizes.OffsetOf(list.Sizes.IndexAt(top)));
            // Measuring one row can move the window: measure the rows still there, one at a time.
            foreach (var row in r.FindAll("article[data-index]").ToList())
            {
                if (row.IsConnected)
                {
                    r.SetRect(row, new Rect(0, 0, 400, 150));
                }
            }
        }

        const double measuredSize = 150, estimate = 100;
        Assert.True(list.GetState().MeasuredCount > (2 * 2) + 64);
        items.Value = [.. Items(2)];
        Assert.Equal(measuredSize * 2, list.Sizes.Total);

        items.Value = [.. Items(2), .. Items(1, firstId: 20)];
        Assert.Equal((measuredSize * 2) + estimate, list.Sizes.Total);
    }
}
