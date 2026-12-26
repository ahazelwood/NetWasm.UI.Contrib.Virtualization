using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>
/// NetWasm.UI gives left before top everywhere. All are doubles, so a swapped pair compiles and scrolls the wrong way:
/// these use a different number for each.
/// </summary>
public class ScrollArgumentTests
{
    private const double Left = 700, Top = 50_000, RowSize = 100;

    private static VirtualList<int> List(VirtualOrientation orientation) => new()
    {
        Items = () => Enumerable.Range(0, 1000).ToList(),
        DefaultSize = RowSize,
        Overscan = 0,
        Orientation = orientation,
    };

    [Fact]
    public void ScrollPosition_takes_left_before_top_in_each_pair()
    {
        var at = new ScrollPosition(1, 2, 3, 4, 5, 6);

        Assert.Equal((1.0, 2.0), (at.Left, at.Top));
        Assert.Equal((3.0, 4.0), (at.ScrollWidth, at.ScrollHeight));
        Assert.Equal((5.0, 6.0), (at.ClientWidth, at.ClientHeight));
    }

    [Fact]
    public void A_vertical_list_follows_top_and_writes_top()
    {
        var list = List(VirtualOrientation.Vertical);
        using var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 300, 500));

        r.Scroll(feed, Left, Top);
        Assert.Equal((int)(Top / RowSize), list.Window.First);

        list.ScrollToIndex(20);
        Assert.Equal((0.0, 20 * RowSize), (feed.ScrollLeft, feed.ScrollTop));
    }

    [Fact]
    public void A_horizontal_list_follows_left_and_writes_left()
    {
        var list = List(VirtualOrientation.Horizontal);
        using var r = TestRenderer.Render(list);
        var strip = r.Find("[data-virtual-list]");
        r.SetRect(strip, new Rect(0, 0, 500, 300));

        r.Scroll(strip, Left, Top);
        Assert.Equal((int)(Left / RowSize), list.Window.First);

        list.ScrollToIndex(20);
        Assert.Equal((20 * RowSize, 0.0), (strip.ScrollLeft, strip.ScrollTop));
    }

    [Fact]
    public void A_masonry_follows_top_and_writes_top()
    {
        var masonry = new VirtualMasonry<int> { Items = () => Enumerable.Range(0, 1000).ToList(), Lanes = 1, DefaultSize = RowSize, Overscan = 0 };
        using var r = TestRenderer.Render(masonry);
        var board = r.Find("[data-virtual-masonry]");
        r.SetRect(board, new Rect(0, 0, 300, 500));

        r.Scroll(board, Left, Top);
        Assert.Contains((int)(Top / RowSize), masonry.Rendered);

        masonry.ScrollToIndex(20);
        Assert.Equal((0.0, 20 * RowSize), (board.ScrollLeft, board.ScrollTop));
    }

    [Fact]
    public void A_list_in_the_page_follows_the_page_top_and_writes_top()
    {
        var list = List(VirtualOrientation.Vertical);
        list.ScrollsWithPage = true;
        using var r = TestRenderer.Render(list);
        r.SetRect(r.Find("[data-virtual-list]"), new Rect(0, -Top, 300, 1000 * RowSize));

        r.ScrollWindow(Left, Top, 500);
        Assert.Equal((int)(Top / RowSize), list.Window.First);

        list.ScrollToIndex(20);
        Assert.Equal((0.0, 20 * RowSize), (r.WindowScrollLeft, r.WindowScrollTop));
    }
}
