using System;
using System.Globalization;

namespace NetWasm.UI.Contrib;

/// <summary>A run of item indexes, both ends included. Empty when <see cref="Last"/> is before <see cref="First"/>.</summary>
public readonly struct ItemRange : IEquatable<ItemRange>
{
    public ItemRange(int first, int last)
    {
        First = first;
        Last = last;
    }

    public static ItemRange Empty => new(0, -1);

    public int First { get; }

    public int Last { get; }

    public int Count => Last < First ? 0 : Last - First + 1;

    public bool IsEmpty => Last < First;

    public bool Contains(int index) => index >= First && index <= Last;

    public bool Equals(ItemRange other) => First == other.First && Last == other.Last;

    public override bool Equals(object? obj) => obj is ItemRange other && Equals(other);

    public override int GetHashCode() => (First * 397) ^ Last;

    // Not an interpolated string: that brings in the formatting of every kind of number.
    public override string ToString() => IsEmpty
        ? "[]"
        : "[" + First.ToString(CultureInfo.InvariantCulture) + ".." + Last.ToString(CultureInfo.InvariantCulture) + "]";

    public static bool operator ==(ItemRange left, ItemRange right) => left.Equals(right);

    public static bool operator !=(ItemRange left, ItemRange right) => !left.Equals(right);
}

/// <summary>Which items to render for a scroll position: the pure arithmetic of a virtual list.</summary>
public static class VirtualWindow
{
    /// <summary>
    /// The items that cover <paramref name="scrollTop"/> to <paramref name="scrollTop"/> +
    /// <paramref name="viewport"/>, widened by <paramref name="overscan"/> pixels on each side. Overscan is in pixels,
    /// not items, so a list of mixed sizes keeps the same margin whatever is near the edges. O(log n).
    /// </summary>
    public static ItemRange Compute(SizeIndex sizes, double scrollTop, double viewport, double overscan)
    {
        if (sizes is null)
        {
            throw new ArgumentNullException(nameof(sizes));
        }

        if (sizes.Count == 0)
        {
            return ItemRange.Empty;
        }

        var top = Math.Max(0, scrollTop - Math.Max(0, overscan));
        var bottom = scrollTop + Math.Max(0, viewport) + Math.Max(0, overscan);
        var first = sizes.IndexAt(top);
        var last = sizes.IndexAt(bottom);
        return new ItemRange(first, Math.Max(first, last));
    }

    /// <summary>
    /// Where to scroll so that item <paramref name="index"/> is at the start, center or end of a viewport of
    /// <paramref name="viewport"/> pixels, from the sizes known now.
    /// </summary>
    public static double ScrollTopFor(SizeIndex sizes, int index, double viewport, ScrollAlign align)
    {
        if (sizes is null)
        {
            throw new ArgumentNullException(nameof(sizes));
        }

        var start = sizes.OffsetOf(index);
        var size = sizes.SizeAt(index);
        var top = align switch
        {
            ScrollAlign.Center => start - (viewport - size) / 2,
            ScrollAlign.End => start + size - viewport,
            _ => start,
        };

        return Math.Max(0, top);
    }
}

/// <summary>Where <see cref="VirtualList{T}.ScrollToIndex"/> puts the item in the viewport.</summary>
public enum ScrollAlign
{
    Start = 0,
    Center = 1,
    End = 2,
}
