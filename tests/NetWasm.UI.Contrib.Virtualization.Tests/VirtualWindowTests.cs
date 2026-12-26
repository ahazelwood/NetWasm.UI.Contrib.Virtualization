using NetWasm.UI.Contrib;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

public class VirtualWindowTests
{
    private static SizeIndex Uniform(int count, double size)
    {
        var index = new SizeIndex();
        index.Reset(count, _ => size);
        return index;
    }

    [Fact]
    public void The_window_covers_the_viewport_and_the_overscan_in_pixels()
    {
        var sizes = Uniform(10_000, 100);

        Assert.Equal(new ItemRange(0, 10), VirtualWindow.Compute(sizes, 0, 800, 200));
        Assert.Equal(new ItemRange(48, 57), VirtualWindow.Compute(sizes, 5000, 500, 200));
        Assert.Equal(new ItemRange(9_990, 9_999), VirtualWindow.Compute(sizes, 999_500, 500, 500));
    }

    [Fact]
    public void Mixed_sizes_take_as_many_items_as_fill_the_pixels()
    {
        // A tall item (an image post) among short ones: the overscan is the same height either way.
        var sizes = new SizeIndex();
        sizes.Reset(100, i => i % 10 == 0 ? 600 : 100);

        var w = VirtualWindow.Compute(sizes, 0, 400, 300);

        Assert.Equal(0, w.First);
        Assert.Equal(2, w.Last);
        Assert.Equal(3, w.Count);
        Assert.True(sizes.OffsetOf(w.Last + 1) >= 700);
    }

    [Fact]
    public void An_empty_list_has_an_empty_window()
    {
        var w = VirtualWindow.Compute(new SizeIndex(), 0, 800, 200);

        Assert.True(w.IsEmpty);
        Assert.Equal(0, w.Count);
        Assert.Equal("[]", w.ToString());
        Assert.False(w.Contains(0));
        Assert.Equal(ItemRange.Empty, w);
    }

    [Fact]
    public void Negative_inputs_are_treated_as_zero()
    {
        var sizes = Uniform(100, 50);

        Assert.Equal(new ItemRange(0, 0), VirtualWindow.Compute(sizes, -40, -10, -5));
        Assert.Throws<ArgumentNullException>(() => VirtualWindow.Compute(null!, 0, 0, 0));
    }

    [Fact]
    public void ScrollTopFor_aligns_an_item()
    {
        var sizes = new SizeIndex();
        sizes.Reset(10, i => i == 5 ? 300 : 100);

        Assert.Equal(500, VirtualWindow.ScrollTopFor(sizes, 5, 400, ScrollAlign.Start));
        Assert.Equal(450, VirtualWindow.ScrollTopFor(sizes, 5, 400, ScrollAlign.Center));
        Assert.Equal(400, VirtualWindow.ScrollTopFor(sizes, 5, 400, ScrollAlign.End));
        Assert.Equal(0, VirtualWindow.ScrollTopFor(sizes, 0, 400, ScrollAlign.End));
        Assert.Throws<ArgumentNullException>(() => VirtualWindow.ScrollTopFor(null!, 0, 0, ScrollAlign.Start));
    }

    [Fact]
    public void Ranges_compare_by_value()
    {
        var a = new ItemRange(3, 9);

        Assert.True(a == new ItemRange(3, 9));
        Assert.True(a != new ItemRange(3, 8));
        Assert.True(a.Equals((object)new ItemRange(3, 9)));
        Assert.Equal(a.GetHashCode(), new ItemRange(3, 9).GetHashCode());
        Assert.Equal("[3..9]", a.ToString());
        Assert.Equal(7, a.Count);
    }

    [Fact]
    public void A_range_equals_no_other_kind_of_value() => Assert.False(new ItemRange(3, 9).Equals("[3..9]"));
}
