using NetWasm.UI.Contrib;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

public class SizeIndexTests
{
    [Fact]
    public void Offsets_and_lookups_match_a_plain_sum_through_appends_and_updates()
    {
        var random = new Random(7);
        var index = new SizeIndex(capacity: 1);
        var plain = new List<double>();

        // Appends grow the storage several times; updates hit every part of the tree.
        for (var step = 0; step < 3000; step++)
        {
            if (plain.Count == 0 || random.Next(3) > 0)
            {
                var size = random.Next(0, 400) + random.NextDouble();
                index.Add(size);
                plain.Add(size);
            }
            else
            {
                var at = random.Next(plain.Count);
                var size = random.Next(0, 400) + 0.5;
                Assert.InRange(index.Set(at, size) - (size - plain[at]), -1e-6, 1e-6);
                plain[at] = size;
            }

            if (step % 97 == 0)
            {
                AssertMatches(index, plain, random);
            }
        }

        AssertMatches(index, plain, random);
    }

    [Fact]
    public void Reset_builds_the_same_tree_as_appending()
    {
        var sizes = Enumerable.Range(0, 1000).Select(i => (double)(i % 13 * 17 + 1)).ToArray();
        var appended = new SizeIndex();
        foreach (var size in sizes)
        {
            appended.Add(size);
        }

        var reset = new SizeIndex();
        reset.Reset(sizes.Length, i => sizes[i]);

        for (var i = 0; i <= sizes.Length; i += 37)
        {
            Assert.Equal(appended.OffsetOf(i), reset.OffsetOf(i));
        }

        Assert.Equal(sizes.Sum(), reset.Total);

        // Smaller again, then appended to: the old tail must not leak into the new sums.
        reset.Reset(3, _ => 10);
        reset.Add(5);
        Assert.Equal(35, reset.Total);
        Assert.Equal(3, reset.IndexAt(34.9));
    }

    [Fact]
    public void IndexAt_clamps_and_finds_the_item_covering_an_offset()
    {
        var index = new SizeIndex();
        Assert.Equal(-1, index.IndexAt(0));

        index.Reset(4, i => new[] { 100d, 0, 50, 25 }[i]);

        Assert.Equal(0, index.IndexAt(-10));
        Assert.Equal(0, index.IndexAt(99.9));

        // An empty item is skipped: the offset where it sits belongs to the next item.
        Assert.Equal(2, index.IndexAt(100));
        Assert.Equal(3, index.IndexAt(150));
        Assert.Equal(3, index.IndexAt(10_000));
        Assert.Equal(175, index.OffsetOf(4));
    }

    [Fact]
    public void Bad_arguments_throw()
    {
        var index = new SizeIndex();
        index.Add(1);

        Assert.Throws<ArgumentOutOfRangeException>(() => index.SizeAt(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.Set(-1, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.OffsetOf(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.Reset(-1, _ => 0));
        Assert.Throws<ArgumentNullException>(() => index.Reset(1, null!));
        Assert.Equal(0, index.Set(0, 1));
    }

    [Fact]
    public void A_million_items_index_quickly()
    {
        // O(n) to build and O(log n) per update: a quadratic version would take minutes here.
        var index = new SizeIndex();
        index.Reset(1_000_000, i => 100 + i % 7);
        for (var i = 0; i < 1_000_000; i += 3)
        {
            index.Set(i, 250);
        }

        Assert.Equal(999_999, index.IndexAt(index.Total - 1));
        Assert.Equal(500_000, index.IndexAt(index.OffsetOf(500_000)));
    }

    private static void AssertMatches(SizeIndex index, List<double> plain, Random random)
    {
        Assert.Equal(plain.Count, index.Count);
        var prefix = new double[plain.Count + 1];
        for (var i = 0; i < plain.Count; i++)
        {
            prefix[i + 1] = prefix[i] + plain[i];
            Assert.Equal(plain[i], index.SizeAt(i));
        }

        for (var i = 0; i <= plain.Count; i++)
        {
            // Sums taken in another order differ in the last bits.
            Assert.InRange(index.OffsetOf(i) - prefix[i], -1e-6, 1e-6);
        }

        for (var probe = 0; probe < 50; probe++)
        {
            var offset = random.NextDouble() * (prefix[^1] + 50);

            // The last item that starts at or before the offset and isn't empty there, clamped to the list.
            var expected = 0;
            while (expected < plain.Count - 1 && prefix[expected + 1] <= offset)
            {
                expected++;
            }

            Assert.Equal(expected, index.IndexAt(offset));
        }
    }
}
