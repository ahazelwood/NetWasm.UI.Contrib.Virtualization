using System;

namespace NwUi.Contrib.Virtual;

/// <summary>
/// The sizes of a list's items, measured or estimated, in a Fenwick tree (binary indexed tree). Changing one size,
/// finding an item's offset and finding the item at an offset each take O(log n), so measuring every row of a long list
/// costs O(n log n) in all, where an array of offsets would cost O(n) per measured row.
/// </summary>
public sealed class SizeIndex
{
    private double[] sizes;

    // 1-based: tree[i] holds the sum of the sizes of items (i - lowbit(i), i], counted from 1.
    private double[] tree;
    private int count;

    public SizeIndex(int capacity = 16)
    {
        if (capacity < 1)
        {
            capacity = 1;
        }

        sizes = new double[capacity];
        tree = new double[capacity + 1];
    }

    /// <summary>The number of items.</summary>
    public int Count => count;

    /// <summary>The sum of all sizes: the height of the whole list.</summary>
    public double Total => OffsetOf(count);

    /// <summary>The size of item <paramref name="index"/>.</summary>
    public double SizeAt(int index)
    {
        CheckIndex(index);
        return sizes[index];
    }

    /// <summary>Adds an item at the end. O(log n), and O(1) amortized for growing the storage.</summary>
    public void Add(double size)
    {
        if (count == sizes.Length)
        {
            Grow(count * 2);
        }

        sizes[count] = size;
        count++;

        // The new node covers (i - lowbit(i), i]: its own size plus the items before it in that range.
        var i = count;
        var from = i - (i & -i);
        tree[i] = size + Prefix(i - 1) - Prefix(from);
    }

    /// <summary>Sets the size of item <paramref name="index"/> and returns how much it changed. O(log n).</summary>
    public double Set(int index, double size)
    {
        CheckIndex(index);
        var delta = size - sizes[index];
        if (delta == 0)
        {
            return 0;
        }

        sizes[index] = size;
        for (var i = index + 1; i <= count; i += i & -i)
        {
            tree[i] += delta;
        }

        return delta;
    }

    /// <summary>
    /// Where item <paramref name="index"/> starts: the sum of the sizes before it. <paramref name="index"/> may be
    /// <see cref="Count"/>, for the end of the list. O(log n).
    /// </summary>
    public double OffsetOf(int index)
    {
        if ((uint)index > (uint)count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return Prefix(index);
    }

    /// <summary>
    /// The item that covers <paramref name="offset"/>: the last one that starts at or before it. Clamped to the list:
    /// 0 before the start, the last item past the end. -1 when the list is empty. O(log n).
    /// </summary>
    public int IndexAt(double offset)
    {
        if (count == 0)
        {
            return -1;
        }

        // Binary lifting down the tree: pos ends as the number of items that end at or before offset.
        var pos = 0;
        var rest = offset;
        for (var step = HighestBit(count); step > 0; step >>= 1)
        {
            var next = pos + step;
            if (next <= count && tree[next] <= rest)
            {
                pos = next;
                rest -= tree[next];
            }
        }

        return pos < count ? pos : count - 1;
    }

    /// <summary>
    /// Replaces all items with <paramref name="newCount"/> sizes from <paramref name="sizeAt"/>. O(n): the tree is
    /// built bottom up, not by n updates.
    /// </summary>
    public void Reset(int newCount, Func<int, double> sizeAt)
    {
        if (newCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(newCount));
        }

        if (sizeAt is null)
        {
            throw new ArgumentNullException(nameof(sizeAt));
        }

        if (newCount > sizes.Length)
        {
            sizes = new double[newCount];
            tree = new double[newCount + 1];
        }

        count = newCount;
        for (var i = 0; i < newCount; i++)
        {
            sizes[i] = sizeAt(i);
        }

        Build();
    }

    private void Grow(int capacity)
    {
        Array.Resize(ref sizes, capacity);
        tree = new double[capacity + 1];
        Build();
    }

    // Linear construction: each node adds its sum to its parent once.
    private void Build()
    {
        Array.Clear(tree, 0, tree.Length);
        for (var i = 1; i <= count; i++)
        {
            tree[i] += sizes[i - 1];
            var parent = i + (i & -i);
            if (parent <= count)
            {
                tree[parent] += tree[i];
            }
        }
    }

    private double Prefix(int items)
    {
        var sum = 0d;
        for (var i = items; i > 0; i -= i & -i)
        {
            sum += tree[i];
        }

        return sum;
    }

    private static int HighestBit(int value)
    {
        var bit = 1;
        while (bit <= value >> 1)
        {
            bit <<= 1;
        }

        return bit;
    }

    private void CheckIndex(int index)
    {
        if ((uint)index >= (uint)count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
    }
}
