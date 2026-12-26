using System.Globalization;
using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>Lengths written into styles, which don't go through .NET's number formatting (it is most of a small app).</summary>
public class LengthTests
{
    private static string TileStyle(double width)
    {
        var masonry = new VirtualMasonry<int>
        {
            Items = () => [1],
            Key = i => i,
            Lanes = 1,
            InitialWidth = width,
            DefaultSize = 100,
            Item = new Slot<int>(_ => Text("tile")),
        };
        using var r = TestRenderer.Render(masonry);
        return r.Find("article").GetAttribute("style")!;
    }

    [Theory]
    [InlineData(12, "12px")]
    [InlineData(12.5, "12.5px")]
    [InlineData(12.34, "12.34px")]
    [InlineData(12.345, "12.345px")]
    [InlineData(12.3456, "12.346px")]
    [InlineData(12.05, "12.05px")]
    [InlineData(12.005, "12.005px")]
    [InlineData(12.0004, "12px")]
    [InlineData(12.9996, "13px")]
    [InlineData(1234567.125, "1234567.125px")]
    public void A_length_has_up_to_three_decimals(double width, string expected) =>
        Assert.EndsWith(";width:" + expected, TileStyle(width));

    [Fact]
    public void A_length_reads_as_the_number_format_would_write_it()
    {
        var random = new Random(267);
        for (var i = 0; i < 300; i++)
        {
            var width = 1 + (random.NextDouble() * Math.Pow(10, i % 7));
            Assert.EndsWith(";width:" + width.ToString("0.###", CultureInfo.InvariantCulture) + "px", TileStyle(width));
        }
    }

    [Theory]
    [InlineData(-3.25, "-3.25px")]
    [InlineData(-0.0001, "0px")]
    [InlineData(0, "0px")]
    public void A_length_may_be_negative(double offset, string expected)
    {
        var list = new VirtualList<int>
        {
            Items = () => Enumerable.Range(0, 1000).ToList(),
            Key = i => i,
            EstimatedSize = _ => 100,
            IsGroupHeader = i => i % 100 == 0,
            StickyOffset = offset,
        };
        using var r = TestRenderer.Render(list);
        r.SetRect(r.Find("[data-virtual-list]"), new Rect(0, 0, 500, 500));
        list.ScrollToIndex(250);

        Assert.EndsWith(";top:" + expected, r.Find("[data-pinned-header]").GetAttribute("style"));
    }

    [Fact]
    public void A_range_reads_as_its_two_ends()
    {
        Assert.Equal("[3..12]", new ItemRange(3, 12).ToString());
        Assert.Equal("[]", ItemRange.Empty.ToString());
    }
}
