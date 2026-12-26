using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib;

/// <summary>
/// The logic of <see cref="VirtualMasonry{T}"/>, over items as objects: one copy serves every item type, and
/// <see cref="VirtualMasonry{T}"/> only converts.
/// </summary>
internal sealed class MasonryCore : Component, INearEndOwner
{
    private const int MaxRealigns = 16;
    private const double EdgeSlack = 2;

    // More than any distance in the view, measured or not.
    private const double AboveView = 1e12;

    // Two roundings of half a pixel: a scroll event nearer than this to the position asked for is that scroll, rounded.
    private const double MaxRounding = 1;

    private readonly Dictionary<object, int> indexOf = new();

    // The lane of each item that has been rendered: it stays there. One never seen goes wherever it fits best.
    private readonly Dictionary<object, int> laneOf = new();
    private readonly Dictionary<object, (double Size, double Width)> measured = new();
    private readonly Signal<IReadOnlyList<Entry>> rows = new(Array.Empty<Entry>());
    private readonly Signal<int> layoutVersion = new(0);
    private readonly Signal<Length> height = new(new Length(0));
    private readonly Signal<int> scrollVersion = new(0);

    private ItemSource list = ItemSource.Empty;
    private object[] keys = Array.Empty<object>();

    // Every item's height and the gap after it, measured or estimated.
    private readonly SizeIndex extents = new();

    // Only the items around the view have a place: those from placedFrom to before placedTo, in the three arrays by index.
    // The lanes grow up and down from there as the view moves, and items far from it are let go, so scrolling and measuring
    // cost what is on the page and not what is in the list. An item let go comes back to the same place: it keeps its lane.
    private int placedFrom;
    private int placedTo;
    private int[] laneAt = Array.Empty<int>();
    private double[] top = Array.Empty<double>();
    private double[] size = Array.Empty<double>();
    private double[] laneStart = Array.Empty<double>();
    private double[] laneEnd = Array.Empty<double>();

    // The mean top of the lanes' first items. Not 0 when more was added above the view in one lane than in another: what is
    // on screen stays level, so the start doesn't.
    private double unevenStart;

    // For the next layout: each lane's item to keep still and where its top was (without an item, where the lane is).
    private (object? Key, double Top, double Score)[] still = Array.Empty<(object?, double, double)>();

    // The rendered items have another place, or index, than their styles and attributes say.
    private bool placesChanged;
    private bool focusedApart;
    private int lanes = 1;
    private double width = -1;
    private double viewport = -1;
    private double scrollTop;

    // Scrolls to send after the flush. A browser rounds each scroll to whole device pixels, so small corrections sent one
    // by one would drift: scrollTop is the exact position, sent whole. While the user scrolls only a relative scroll keeps
    // their momentum: those go out in whole pixels, and carry is what is left of them (scrollTop is asked + carry then).
    private bool scrollPending;
    private bool scrollAbsolute;
    private double scrollBy;
    private double asked;
    private double carry;
    private bool scrollSent;
    private bool userScrolling;
    private Element? scroller;
    private object? focusedKey;

    // The feed's keys, unless turned off.
    private FeedKeys? feedKeys;
    private bool rowTookFocus;
    private (object Key, double Shift)? anchor;

    // The item being kept still, until the user's next input: the target of a jump, or the item a list change kept.
    // Later layouts and list changes keep it too, so tiles around it settling, or items added in other lanes, don't
    // move what the user is reading.
    private object? heldKey;
    private VirtualAnchorMode pin;
    private object? aligning;
    private int realigns;
    private bool layoutQueued;
    private bool disposed;
    private Action? runQueuedLayout;
    private readonly List<int> pickedBuffer = new();

    /// <summary>The items (read in a tracked scope: a new list updates the view).</summary>
    public Func<ItemSource>? Items { get; set; }

    /// <summary>The number of lanes; 0 (the default) for as many as fit at <see cref="MinLaneWidth"/>.</summary>
    public int Lanes { get; set; }

    /// <summary>The narrowest a lane gets when <see cref="Lanes"/> is 0, in pixels.</summary>
    public double MinLaneWidth { get; set; } = 240;

    /// <summary>Space between lanes and between items in a lane, in pixels.</summary>
    public double Gap { get; set; }

    /// <summary>The estimated height of an item without <c>EstimatedSize</c>.</summary>
    public double DefaultSize { get; set; } = 240;

    /// <summary>How many pixels beyond each edge of the viewport are rendered.</summary>
    public double Overscan { get; set; } = 600;

    /// <summary>The width assumed before the element is measured, and on the server.</summary>
    public double InitialWidth { get; set; } = 1000;

    /// <summary>The viewport height assumed before the element is measured, and on the server.</summary>
    public double InitialViewport { get; set; } = 800;

    /// <summary>An item's content.</summary>
    public Func<object?, Content>? Item { get; set; }

    /// <summary>
    /// What stays still when items change or settle: by default what is on screen; <see cref="VirtualAnchorMode.Start"/>
    /// keeps a view at the top there, and <see cref="VirtualAnchorMode.End"/> keeps a view at the bottom there. Read at
    /// each change, so it may be set later.
    /// </summary>
    public VirtualAnchorMode AnchorMode { get; set; }

    /// <summary>The feed's accessible name (<c>aria-label</c>).</summary>
    public string? Label { get; set; }

    /// <summary>
    /// The feed's keys (WAI-ARIA APG): Page Down and Page Up move focus to the next and previous article, from the one
    /// that has focus or holds it. On by default; turn it off when articles hold controls that use those keys, such as a
    /// text area.
    /// </summary>
    public bool FeedKeys { get; set; } = true;

    /// <summary>
    /// Where Ctrl+Home moves focus out of the feed: this element, or its first focusable descendant (an element before
    /// the feed, such as a heading with <c>tabindex="-1"</c> or a toolbar). Without one, Ctrl+Home keeps its usual action.
    /// Read when the feed is built.
    /// </summary>
    public Element? BeforeFeed { get; set; }

    /// <summary>Like <see cref="BeforeFeed"/>, for Ctrl+End and an element after the feed.</summary>
    public Element? AfterFeed { get; set; }

    /// <summary>Called when the bottom of the shortest lane comes within <see cref="NearEndThreshold"/> pixels.</summary>
    public Func<CancellationToken, Task>? OnNearEnd { get; set; }

    // Loading more near the end, when OnNearEnd is set: made only by its setter (see GroupFeature).
    public NearEndFeature? NearEnd { get; set; }

    /// <summary>What shows when <see cref="OnNearEnd"/> failed every attempt.</summary>
    public Slot<BoundedLoader>? LoadError { get; set; }

    /// <summary>How close to the end, in pixels, <see cref="OnNearEnd"/> is called.</summary>
    public double NearEndThreshold { get; set; } = 800;

    /// <summary>False once there is nothing more to load.</summary>
    public Func<bool>? HasMore { get; set; }

    /// <summary>The most attempts for one load, the first included.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>The delay before the first retry of a failed load; each later one doubles it.</summary>
    public int RetryDelayMs { get; set; } = 500;

    /// <summary>The number of lanes now.</summary>
    public int LaneCount => lanes;

    /// <summary>The number of items.</summary>
    public int Count => list.Count;

    /// <summary>The indexes of the items rendered now, in order.</summary>
    public IReadOnlyList<int> Rendered
    {
        get
        {
            var now = rows.Value;
            var indexes = new int[now.Count];
            for (var i = 0; i < indexes.Length; i++)
            {
                indexes[i] = IndexOfKey(now[i].Key);
            }

            return indexes;
        }
    }

    /// <summary>The height of the content: the tallest lane.</summary>
    public double ContentHeight => height.Peek().Px;

    /// <summary>The loader behind <see cref="OnNearEnd"/>, or null without it.</summary>
    public BoundedLoader? NearEndLoader => NearEnd?.Loader;

    /// <summary>Where item <paramref name="index"/> is: its lane and its top, in pixels from the content's top.</summary>
    public (int Lane, double Top) PlaceOf(int index) => ((uint)index < (uint)list.Count)
        ? Locate(index)
        : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>
    /// Scrolls so item <paramref name="index"/> is at the top of the view, held there as sizes settle. With
    /// <see cref="VirtualAnchorMode.End"/>, the last item takes the view to the end of the longest lane.
    /// </summary>
    public void ScrollToIndex(int index)
    {
        if ((uint)index >= (uint)list.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        aligning = keys[index];
        heldKey = keys[index];
        realigns = 0;
        if (!IsPlaced(index) || placedFrom == 0)
        {
            // Another place is shown: nothing on screen has to stay level, so the lanes start level again.
            StartAt(index);
        }

        AlignTo(index);
        Show();
    }

    // As in VirtualListCore: for the feed's keys, what is in view stays where it is and is held.
    private void Reveal(int index)
    {
        if (IsPlaced(index) && top[index] >= scrollTop && top[index] + size[index] <= scrollTop + Viewport)
        {
            aligning = null;
            heldKey = keys[index];
            return;
        }

        ScrollToIndex(index);
    }

    private void KeepScroll()
    {
        scrollPending = scrollAbsolute = true;
        scrollVersion.Value++;
    }

    protected override Node Build()
    {
        var items = Items ?? throw new InvalidOperationException("Set Items.");

        // Made now, not by the setter: the attempts and the delay may be set after OnNearEnd.
        NearEnd?.Prepare();
        SetWidth(InitialWidth);
        _ = new Effect(() =>
        {
            var next = items();
            Scheduler.Untracked(() => SetList(next));
        });

        var element = scroller = Div(
            Splat(Attributes, null, "overflow-y:auto;overflow-anchor:none;position:relative"),
            Attr("data-virtual-masonry", string.Empty),
            On("scroll", OnScroll, ListenerFlags.Passive | ListenerFlags.ScrollPosition),
            On("wheel", UserScrolls, ListenerFlags.Passive),
            On("touchstart", UserScrolls, ListenerFlags.Passive),
            On("keydown", UserScrolls, ListenerFlags.Passive),
            On("pointerdown", UserScrolls, ListenerFlags.Passive),
            FeedKeys
                ? (feedKeys = new()).Listener(
                    () => focusedKey is { } focused ? IndexOfKey(focused) : -1,
                    () => list.Count,
                    index => keys[index],
                    Reveal,
                    KeepScroll,
                    BeforeFeed,
                    AfterFeed)
                : Spread(),
            On("focusin", () =>
            {
                if (rowTookFocus)
                {
                    rowTookFocus = false;
                }
                else if (focusedKey is not null)
                {
                    focusedKey = null;
                    Show();
                }
            }),
            On("focusout", e =>
            {
                if (!e.RelatedInside && focusedKey is not null)
                {
                    focusedKey = null;
                    Show();
                }
            }),
            Div(
                Attr("data-masonry-content", string.Empty),

                // Not the scroller: only articles belong in a feed, and the error row is beside them.
                Attr("role", "feed"),
                Attr("aria-busy", () => NearEnd?.Busy == true ? "true" : "false"),
                Label is { } label ? Attr("aria-label", label) : Spread(),
                Style(() => "position:relative;height:" + height.Value.ToString()),
                new For<Entry, object>(() => rows.Value, e => e.Key, RenderItem)),
            NearEnd is { } nearEnd ? When(() => nearEnd.Failed, nearEnd.ErrorRow) : Spread());

        // After the content's height: a scroll past the old end would be cut short.
        _ = new Effect(() =>
        {
            _ = scrollVersion.Value;
            Scheduler.Untracked(SendScrollWrites);
        });

        OnResize(element, rect =>
        {
            var changed = false;
            if (rect.Height > 0 && rect.Height != viewport)
            {
                viewport = rect.Height;
                changed = true;
            }

            if (rect.Width > 0 && Math.Abs(rect.Width - width) > 0.5)
            {
                CaptureAnchor();
                SetWidth(rect.Width);
                ResetExtents();
                Place(everything: true);
                Realign();
                Show();
                return;
            }

            if (changed)
            {
                Show();
            }
        });

        OnCleanup(() =>
        {
            disposed = true;
            NearEnd?.Dispose();
        });

        return element;
    }

    private double Viewport => viewport > 0 ? viewport : InitialViewport;

    // To the end of the shortest lane, which runs out first: that is where the gap would show. An empty masonry is at
    // its end.
    double INearEndOwner.RemainingBelow
    {
        get
        {
            var end = placedTo < list.Count ? EstimatedEnd : laneEnd[LowestOf(laneEnd)];
            return list.Count == 0 ? 0 : end - (scrollTop + Viewport);
        }
    }

    void INearEndOwner.AfterLoad() => Show();

    private double LaneWidth => Math.Max(0, (width - (Gap * (lanes - 1))) / lanes);

    private void SetWidth(double next)
    {
        width = next;
        var count = Lanes > 0 ? Lanes : Math.Max(1, (int)Math.Floor((width + Gap) / Math.Max(1, Math.Max(1, MinLaneWidth) + Gap)));
        if (count != lanes || laneEnd.Length != count)
        {
            // Another number of lanes: every item is placed again.
            lanes = count;
            laneOf.Clear();
            laneStart = new double[count];
            laneEnd = new double[count];
            placedFrom = placedTo = 0;
            still = new (object?, double, double)[count];
        }
    }

    private int IndexOfKey(object key) => indexOf.TryGetValue(key, out var index) ? index : -1;

    private void SetList(ItemSource next)
    {
        CaptureAnchor();
        list = next;
        var n = next.Count;
        if (keys.Length < n)
        {
            var capacity = Math.Max(n, keys.Length * 2);
            keys = new object[capacity];
            laneAt = new int[capacity];
            top = new double[capacity];
            size = new double[capacity];
        }

        indexOf.Clear();
        for (var i = 0; i < n; i++)
        {
            var key = next.KeyAt(i);
            keys[i] = key;
            indexOf[key] = i;
        }

        Array.Clear(keys, n, keys.Length - n);
        Prune(laneOf, n);
        Prune(measured, n);
        ResetExtents();
        if (pin != VirtualAnchorMode.None)
        {
            // Held at an edge, which is another item's now: an earlier jump to the one that was there is over.
            aligning = null;
        }

        var keep = anchor?.Key;
        Place(everything: true);
        if (keep is not null && IndexOfKey(keep) >= 0)
        {
            heldKey = keep;
        }

        Show();
    }

    private void ResetExtents() => extents.Reset(list.Count, index => SizeOf(index) + Gap);

    // Lanes and sizes of items that left stay in case they come back, but not without bound.
    private void Prune<TValue>(Dictionary<object, TValue> map, int count)
    {
        if (map.Count <= 2 * count + 64)
        {
            return;
        }

        var kept = new List<KeyValuePair<object, TValue>>();
        foreach (var entry in map)
        {
            if (indexOf.ContainsKey(entry.Key))
            {
                kept.Add(entry);
            }
        }

        map.Clear();
        foreach (var entry in kept)
        {
            map[entry.Key] = entry.Value;
        }
    }

    private double SizeOf(int index)
    {
        if (measured.TryGetValue(keys[index], out var m) && Math.Abs(m.Width - LaneWidth) <= 0.5)
        {
            return m.Size;
        }

        return list.EstimateAt(index, DefaultSize);
    }

    private bool IsPlaced(int index) => index >= placedFrom && index < placedTo;

    private double MaxScrollTop => Math.Max(0, height.Peek().Px - Viewport);

    // Where the lanes would end if the items not placed yet filled them evenly.
    private double EstimatedEnd => Mean(laneEnd) + ((extents.Total - extents.OffsetOf(placedTo)) / lanes);

    // Another list, width or sizes: gives the items around the view their places again. What CaptureAnchor chose stays where
    // it is in every lane, and the rest moves away from it. `everything` is for another list or width, which cost O(n) anyway.
    private void Place(bool everything)
    {
        placesChanged = true;
        var edge = pin;
        var follow = anchor;
        pin = VirtualAnchorMode.None;
        anchor = null;
        var index = follow is { } a ? IndexOfKey(a.Key) : -1;
        if (edge == VirtualAnchorMode.Start)
        {
            StartAt(0);
            ScrollTo(0);
        }
        else if (laneOf.Count > 0 && StackAround(index))
        {
            if (everything)
            {
                unevenStart = MeasureStart();
            }

            // What the eye was on may have left the list: then no further than the end, where the browser would stop it.
            Settle(toEnd: edge == VirtualAnchorMode.End, clamp: everything && index < 0);
        }
        else if (index >= 0)
        {
            // Another number of lanes: every item is placed anew, and the view follows the one the eye was on.
            StartAt(index);
            MoveTo(top[index] + follow!.Value.Shift);
            Settle(toEnd: edge == VirtualAnchorMode.End, clamp: false);
        }
        else
        {
            StartNear(scrollTop);
            Settle(toEnd: edge == VirtualAnchorMode.End, clamp: true);
        }
    }

    // Places what is in view, then holds the view at the end or lets it go no further. The end is an estimate until the last
    // items are placed, which going there does, so this looks again, a few times at most.
    private void Settle(bool toEnd, bool clamp)
    {
        FillView();
        for (var i = 0; i < 3 && (toEnd || (clamp && scrollTop > MaxScrollTop)) && Math.Abs(scrollTop - MaxScrollTop) > 0.01; i++)
        {
            ScrollTo(MaxScrollTop);
            FillView();
        }
    }

    private void ScrollTo(double y)
    {
        if (Math.Abs(y - scrollTop) > 0.01)
        {
            scrollTop = y;
            scrollPending = scrollAbsolute = true;
        }
    }

    // Stacks the items from the first to the last of those kept still, then moves each lane so that its own is where it was.
    // False when none of them is in the list any more.
    private bool StackAround(int eye)
    {
        // One that is now far from the rest in order can't stay on screen with them: it is left out, or every item between
        // would be placed.
        var reach = 64 + (2 * rows.Peek().Count);
        var kept = new int[lanes];
        int first = int.MaxValue, last = -1;
        for (var l = 0; l < lanes; l++)
        {
            kept[l] = still[l].Key is { } key ? IndexOfKey(key) : -1;
            if (kept[l] < 0)
            {
                continue;
            }

            if (eye < 0)
            {
                eye = kept[l];
            }

            if (Math.Abs(kept[l] - eye) > reach)
            {
                kept[l] = -1;
                continue;
            }

            first = Math.Min(first, kept[l]);
            last = Math.Max(last, kept[l]);
        }

        if (last < 0)
        {
            return false;
        }

        for (var l = 0; l < lanes; l++)
        {
            laneStart[l] = laneEnd[l] = still[l].Top;
        }

        placedFrom = placedTo = first;
        while (placedTo <= last)
        {
            AddBelow();
        }

        var by = new double[lanes];
        for (var l = 0; l < lanes; l++)
        {
            by[l] = kept[l] >= 0 ? still[l].Top - top[kept[l]] : 0;
            laneStart[l] += by[l];
            laneEnd[l] += by[l];
        }

        for (var i = placedFrom; i < placedTo; i++)
        {
            top[i] += by[laneAt[i]];
        }

        return true;
    }

    // Starts from the first item, with the lanes level, and leaves the places around item `index`. O(index).
    private void StartAt(int index)
    {
        placesChanged = true;
        Array.Clear(laneStart, 0, lanes);
        Array.Clear(laneEnd, 0, lanes);
        unevenStart = 0;
        placedFrom = placedTo = 0;
        while (placedTo <= index)
        {
            AddBelow();
            if (placedTo - placedFrom > 3 * lanes)
            {
                RemoveAbove();
            }
        }
    }

    // Starts in the middle, for a view far from any place known (the scrollbar was dragged): the lanes start level a little
    // before the item that would be there. O(log n).
    private void StartNear(double y)
    {
        placesChanged = true;
        var at = Math.Max(0, extents.IndexAt(Math.Max(0, y) * lanes) - (3 * lanes));
        var level = Math.Floor(extents.OffsetOf(at) / lanes);
        for (var l = 0; l < lanes; l++)
        {
            laneStart[l] = laneEnd[l] = level;
        }

        unevenStart = 0;
        placedFrom = placedTo = at;
    }

    // An item stays in the lane it was rendered in; one never seen goes in the lane that is shortest there.
    private void AddBelow()
    {
        var i = placedTo++;
        size[i] = extents.SizeAt(i) - Gap;
        var lane = laneAt[i] = laneOf.TryGetValue(keys[i], out var own) ? own : LowestOf(laneEnd);
        top[i] = laneEnd[lane];
        laneEnd[lane] += size[i] + Gap;
    }

    private void AddAbove()
    {
        var i = --placedFrom;
        size[i] = extents.SizeAt(i) - Gap;
        var lane = laneAt[i] = laneOf.TryGetValue(keys[i], out var own) ? own : HighestOf(laneStart);
        laneStart[lane] -= size[i] + Gap;
        top[i] = laneStart[lane];
    }

    private void RemoveAbove()
    {
        var i = placedFrom++;
        laneStart[laneAt[i]] = top[i] + size[i] + Gap;
    }

    private void RemoveBelow()
    {
        var i = --placedTo;
        laneEnd[laneAt[i]] = top[i];
    }

    // Gives every item in view plus overscan a place, and lets those outside it go.
    private void FillView()
    {
        // Twice at most: the start of the list can be nearer than was thought, which moves the view within it.
        for (var pass = 0; pass < 2; pass++)
        {
            var from = scrollTop - Overscan;
            var to = scrollTop + Viewport + Overscan;
            if (laneEnd[HighestOf(laneEnd)] < from - Viewport || laneStart[LowestOf(laneStart)] > to + Viewport)
            {
                StartNear(scrollTop);
            }

            while (placedTo < list.Count && laneEnd[LowestOf(laneEnd)] <= to)
            {
                AddBelow();
            }

            while (placedFrom > 0 && laneStart[HighestOf(laneStart)] >= from)
            {
                AddAbove();
            }

            while (placedTo - placedFrom > 1 && top[placedTo - 1] > to)
            {
                RemoveBelow();
            }

            while (placedTo - placedFrom > 1 && top[placedFrom] + size[placedFrom] < from)
            {
                RemoveAbove();
            }

            if (!AlignStart())
            {
                break;
            }
        }

        var end = laneEnd[HighestOf(laneEnd)];
        height.Value = new Length(list.Count == 0 ? 0 : Math.Max(0, (placedTo < list.Count ? Math.Max(end, EstimatedEnd) : end) - Gap));
    }

    // Moves the items and the view by the same amount, so that the space above is what the items there take: the first one is
    // at the top, or, while it has no place, the lanes start where their share of the sizes before them ends. In whole
    // pixels, as a scroll the user has going is moved: with a part of one, everything on screen would tremble.
    private bool AlignStart()
    {
        var by = placedFrom == 0
            ? Math.Ceiling(-laneStart[LowestOf(laneStart)] - 0.01)
            : Math.Round((extents.OffsetOf(placedFrom) / lanes) + unevenStart - Mean(laneStart));
        if (by != 0)
        {
            placesChanged = true;
            for (var i = placedFrom; i < placedTo; i++)
            {
                top[i] += by;
            }

            for (var l = 0; l < lanes; l++)
            {
                laneStart[l] += by;
                laneEnd[l] += by;
            }

            MoveTo(scrollTop + by);
        }

        if (placedFrom == 0)
        {
            unevenStart = Mean(laneStart);
        }

        return by != 0;
    }

    // The mean top of the lanes' first items, once those above the view are placed up to the first one. O(n).
    private double MeasureStart()
    {
        var starts = (double[])laneStart.Clone();
        for (var i = placedFrom - 1; i >= 0; i--)
        {
            starts[laneOf.TryGetValue(keys[i], out var own) ? own : HighestOf(starts)] -= extents.SizeAt(i);
        }

        return Mean(starts) - starts[LowestOf(starts)];
    }

    // Where an item is, or would be if the view went there from where it is now.
    private (int Lane, double Top) Locate(int index)
    {
        if (IsPlaced(index))
        {
            return (laneAt[index], top[index]);
        }

        var below = index >= placedTo;
        var edges = (double[])(below ? laneEnd : laneStart).Clone();
        for (var i = below ? placedTo : placedFrom - 1; ; i += below ? 1 : -1)
        {
            var lane = laneOf.TryGetValue(keys[i], out var own) ? own : below ? LowestOf(edges) : HighestOf(edges);
            if (!below)
            {
                edges[lane] -= extents.SizeAt(i);
            }

            if (i == index)
            {
                return (lane, edges[lane]);
            }

            if (below)
            {
                edges[lane] += extents.SizeAt(i);
            }
        }
    }

    // The first lane with the lowest value.
    private static int LowestOf(double[] values)
    {
        var lowest = 0;
        for (var l = 1; l < values.Length; l++)
        {
            if (values[l] < values[lowest])
            {
                lowest = l;
            }
        }

        return lowest;
    }

    // The first lane with the highest value.
    private static int HighestOf(double[] values)
    {
        var highest = 0;
        for (var l = 1; l < values.Length; l++)
        {
            if (values[l] > values[highest])
            {
                highest = l;
            }
        }

        return highest;
    }

    private static double Mean(double[] values)
    {
        var sum = 0d;
        foreach (var value in values)
        {
            sum += value;
        }

        return sum / values.Length;
    }

    // After sizes were measured: lays out what is around the view again, keeping what is on screen where it is.
    private void Relayout()
    {
        CaptureAnchor();
        Place(everything: false);
        Realign();
        Show();
    }

    // What the next layout keeps still: in each lane the item in view whose top is nearest the view's top. The view then
    // follows the one the eye is on, or, by AnchorMode, the edge it is held at.
    private void CaptureAnchor()
    {
        anchor = null;
        pin = VirtualAnchorMode.None;
        if ((AnchorMode & VirtualAnchorMode.Start) != 0 && scrollTop <= EdgeSlack)
        {
            pin = VirtualAnchorMode.Start;
            return;
        }

        for (var l = 0; l < lanes; l++)
        {
            still[l] = (null, laneEnd[l], double.MaxValue);
        }

        // Nearest the view's top is what the eye is on (in lanes, the first item in order can start well above the view).
        // A measured one in preference: one still at its estimate (just added, say) is about to change size, and the items
        // above it in its lane with it, so holding it would let the rest move.
        var best = -1;
        var bestScore = double.MaxValue;
        for (var i = placedFrom; i < placedTo; i++)
        {
            if (top[i] + size[i] <= scrollTop)
            {
                // Above the view: only for a lane with nothing in it, which has ended there.
                if (still[laneAt[i]].Score >= AboveView)
                {
                    still[laneAt[i]] = (keys[i], top[i], AboveView);
                }

                continue;
            }

            var score = Math.Abs(top[i] - scrollTop) + (IsMeasured(i) ? 0 : 1e9);
            if (score < bestScore)
            {
                best = i;
                bestScore = score;
            }

            if (score < still[laneAt[i]].Score)
            {
                still[laneAt[i]] = (keys[i], top[i], score);
            }
        }

        if ((AnchorMode & VirtualAnchorMode.End) != 0 && list.Count > 0 && scrollTop + Viewport >= height.Peek().Px - EdgeSlack)
        {
            pin = VirtualAnchorMode.End;
            return;
        }

        if (heldKey is { } held && IndexOfKey(held) is var h && IsPlaced(h))
        {
            best = h;
            still[laneAt[h]] = (held, top[h], 0);
        }

        if (best >= 0)
        {
            anchor = (keys[best], scrollTop - top[best]);
        }
    }

    private bool IsMeasured(int index) =>
        measured.TryGetValue(keys[index], out var m) && Math.Abs(m.Width - LaneWidth) <= 0.5;

    // Moves the view by a correction, which leaves a scroll that the user has going.
    private void MoveTo(double y)
    {
        y = Math.Max(0, y);
        if (Math.Abs(y - scrollTop) > 0.01)
        {
            scrollBy += y - scrollTop;
            scrollTop = y;
            scrollPending = true;
        }
    }

    private void AlignTo(int index)
    {
        if (!IsPlaced(index))
        {
            StartAt(index);
        }

        // There first, as the end isn't known before the items below it have a place, and then no further than the end. With
        // lanes of different lengths the last item can be well above the end: a view to be held there goes to the end itself.
        var from = scrollTop;
        scrollTop = top[index];
        Settle(toEnd: index == list.Count - 1 && (AnchorMode & VirtualAnchorMode.End) != 0, clamp: true);
        if (Math.Abs(scrollTop - from) > 0.01)
        {
            scrollPending = scrollAbsolute = true;
            realigns++;
        }
    }

    private void Realign()
    {
        if (aligning is null)
        {
            return;
        }

        var index = IndexOfKey(aligning);
        if (index < 0 || realigns >= MaxRealigns)
        {
            aligning = null;
            return;
        }

        AlignTo(index);
    }

    private void UserScrolls()
    {
        aligning = null;
        heldKey = null;
        userScrolling = true;
    }

    private void OnScroll(DomEvent e)
    {
        if (e.Scroll is not { } at)
        {
            return;
        }

        // One event follows the scrolls sent in a frame: at the position asked for, give or take the browser's rounding,
        // it is that scroll. Anything else is the user's.
        if (scrollSent && Math.Abs(asked - at.Top) <= MaxRounding)
        {
            userScrolling = false;
        }
        else
        {
            asked = at.Top;
            carry = 0;
            userScrolling = true;
        }

        scrollSent = false;
        scrollTop = asked + carry;
        if (at.ClientHeight > 0)
        {
            viewport = at.ClientHeight;
        }

        // Scrolling doesn't always come with an input event (a fling that was still running, find-in-page): an item out
        // of view is let go, or later layouts would keep it still and let what is on screen move.
        if (heldKey is { } held && IndexOfKey(held) is var h
            && (!IsPlaced(h) || top[h] + size[h] < scrollTop - EdgeSlack || top[h] > scrollTop + Viewport + EdgeSlack))
        {
            heldKey = null;
        }

        Show();
    }

    private void Measured(object key, Rect rect)
    {
        var index = IndexOfKey(key);
        if (index < 0 || rect.Height <= 0)
        {
            return;
        }

        if (measured.TryGetValue(key, out var old) && Math.Abs(old.Size - rect.Height) < 0.01 && Math.Abs(old.Width - rect.Width) <= 0.5)
        {
            return;
        }

        measured[key] = (rect.Height, rect.Width);
        extents.Set(index, SizeOf(index) + Gap);
        if (layoutQueued)
        {
            return;
        }

        // Items report their sizes one by one: lay out once, after all of this update's reports.
        layoutQueued = true;
        Scheduler.AfterFlush(runQueuedLayout ??= () =>
        {
            layoutQueued = false;
            if (!disposed)
            {
                Relayout();
            }
        });
    }

    /// <summary>Shows the items that meet the view plus overscan: O(rendered · lanes + log n).</summary>
    private void Show()
    {
        FillView();
        var from = scrollTop - Overscan;
        var to = scrollTop + Viewport + Overscan;
        var picked = pickedBuffer;
        picked.Clear();
        for (var i = placedFrom; i < placedTo; i++)
        {
            if (top[i] + size[i] >= from && top[i] <= to)
            {
                picked.Add(i);
                laneOf.TryAdd(keys[i], laneAt[i]);
            }
        }

        if (focusedKey is { } focused && IndexOfKey(focused) is var f && f >= 0 && !picked.Contains(f))
        {
            picked.Add(f);
            picked.Sort();
            focusedApart = placesChanged = true;

            // It has none after the number of lanes changed.
            laneOf.TryAdd(focused, f % lanes);
        }
        else if (focusedApart)
        {
            // In view again: it has a place of its own now, and not the one worked out for it.
            focusedApart = false;
            placesChanged = true;
        }

        if (placesChanged)
        {
            placesChanged = false;
            layoutVersion.Value++;
        }

        // The rendered items change far less often than the view moves: compare before building a new list.
        var current = rows.Peek();
        var same = current.Count == picked.Count;
        for (var k = 0; same && k < picked.Count; k++)
        {
            var i = picked[k];
            same = Equals(current[k].Key, keys[i]) && Equals(current[k].Item, list.ItemAt(i));
        }

        if (!same)
        {
            var next = new Entry[picked.Count];
            for (var k = 0; k < next.Length; k++)
            {
                next[k] = new Entry(keys[picked[k]], list.ItemAt(picked[k]));
            }

            rows.Value = next;
        }

        NearEnd?.Check();
        if (scrollPending)
        {
            scrollVersion.Value++;
        }
    }

    private void SendScrollWrites()
    {
        if (!scrollPending)
        {
            return;
        }

        if (userScrolling && !scrollAbsolute)
        {
            carry += scrollBy;
            var by = Math.Round(carry);
            carry -= by;
            asked += by;
            if (by != 0)
            {
                scrollSent = true;
                scroller?.ScrollBy(0, by);
            }
        }
        else
        {
            asked = scrollTop;
            carry = 0;
            scrollSent = true;
            scroller?.ScrollTo(0, asked);
        }

        scrollPending = scrollAbsolute = false;
        scrollBy = 0;
    }

    private Node RenderItem(Entry entry)
    {
        var key = entry.Key;
        var element = El(
            "article",
            Attr("tabindex", "0"),
            Attr("data-index", () => Format(IndexAt(key))),
            Attr("data-lane", () => Format(LaneAt(key))),
            Attr("aria-posinset", () => Format(IndexAt(key) + 1)),
            Attr("aria-setsize", () =>
            {
                _ = layoutVersion.Value;
                return HasMore?.Invoke() ?? OnNearEnd is not null ? "-1" : Format(list.Count);
            }),
            Style(() => PlaceStyle(key)),
            On("focusin", () =>
            {
                focusedKey = key;
                rowTookFocus = true;
            }),
            Item is { } item ? item(entry.Item) : Text(entry.Item?.ToString() ?? string.Empty));
        OnResize(element, rect => Measured(key, rect));
        feedKeys?.Rendered(key, element);
        return element;
    }

    private int IndexAt(object key)
    {
        _ = layoutVersion.Value;
        return IndexOfKey(key);
    }

    private int LaneAt(object key)
    {
        _ = layoutVersion.Value;
        return laneOf.TryGetValue(key, out var lane) ? lane : -1;
    }

    private string PlaceStyle(object key)
    {
        var index = IndexAt(key);
        if (index < 0)
        {
            // A tile whose item has left the list, until it goes: hidden as the list's kept rows are, taking no room.
            return VirtualListCore.KeptStyle;
        }

        // One kept for its focus only is about where it would be, which is near enough for a browser to scroll to it.
        var y = IsPlaced(index) ? top[index]
            : index < placedFrom ? (extents.OffsetOf(index) / lanes) + unevenStart
            : Mean(laneEnd) + ((extents.OffsetOf(index) - extents.OffsetOf(placedTo)) / lanes);
        var w = LaneWidth;

        // From the start side: lanes run right to left on a right-to-left page, as its text does.
        return "position:absolute;box-sizing:border-box;inset-inline-start:" + Css.Px(laneOf[key] * (w + Gap)) + ";top:" + Css.Px(y)
            + ";width:" + Css.Px(w);
    }

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

    private readonly struct Entry : IEquatable<Entry>
    {
        public Entry(object key, object? item)
        {
            Key = key;
            Item = item;
        }

        public object Key { get; }

        public object? Item { get; }

        public bool Equals(Entry other) => Equals(Key, other.Key) && Equals(Item, other.Item);
    }
}
