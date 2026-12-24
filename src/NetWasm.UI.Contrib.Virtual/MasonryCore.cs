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
    private int[] laneAt = Array.Empty<int>();
    private double[] top = Array.Empty<double>();
    private double[] size = Array.Empty<double>();
    private List<int>[] byLane = Array.Empty<List<int>>();
    private double[] laneHeight = Array.Empty<double>();

    // The space above each lane's first item: what keeps the lanes level with each other on screen when more was added,
    // or turned out taller, above the view in one than in another. At least one lane has none.
    private double[] lead = Array.Empty<double>();

    // For the next layout: each lane's item to keep still and where its top was (without an item, where the lane ended).
    private (object? Key, double Top, double Score)[] still = Array.Empty<(object?, double, double)>();
    private bool holding;

    // How far the last layout moved what it kept still.
    private double shifted;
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
        ? (laneAt[index], top[index])
        : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Scrolls so item <paramref name="index"/> is at the top of the view, held there as sizes settle.</summary>
    public void ScrollToIndex(int index)
    {
        if ((uint)index >= (uint)list.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        aligning = keys[index];
        heldKey = keys[index];
        realigns = 0;
        if (Array.Exists(lead, space => space > 0))
        {
            // Another place is shown: nothing on screen has to stay level, so the lanes start at the top again.
            Layout();
        }

        AlignTo(index);
        Show();
    }

    // As in VirtualListCore: for the feed's keys, what is in view stays where it is and is held.
    private void Reveal(int index)
    {
        if (top[index] >= scrollTop && top[index] + size[index] <= scrollTop + Viewport)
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
            // Read here, tracked: a list that tracks its own reads (an observable list kept in a model, returned
            // by a getter that reads nothing reactive) then updates the view when it changes in place. A plain
            // list tracks nothing, so this costs it one call.
            _ = next.Count;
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
                SetWidth(rect.Width);
                Relayout();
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
            var shortest = double.MaxValue;
            foreach (var h in laneHeight)
            {
                shortest = Math.Min(shortest, h);
            }

            return list.Count == 0 ? 0 : shortest - (scrollTop + Viewport);
        }
    }

    void INearEndOwner.AfterLoad() => Show();

    private double LaneWidth => Math.Max(0, (width - (Gap * (lanes - 1))) / lanes);

    private void SetWidth(double next)
    {
        width = next;
        var count = Lanes > 0 ? Lanes : Math.Max(1, (int)Math.Floor((width + Gap) / (Math.Max(1, MinLaneWidth) + Gap)));
        if (count != lanes || byLane.Length != count)
        {
            // Another number of lanes: every item is placed again.
            lanes = count;
            laneOf.Clear();
            byLane = new List<int>[count];
            for (var l = 0; l < count; l++)
            {
                byLane[l] = new List<int>();
            }

            laneHeight = new double[count];
            lead = new double[count];
            still = new (object?, double, double)[count];
        }
    }

    private int IndexOfKey(object key) => indexOf.TryGetValue(key, out var index) ? index : -1;

    private void SetList(ItemSource next)
    {
        CaptureAnchor();
        var keep = anchor?.Key;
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
        Layout();
        RestoreAnchor();
        if (keep is not null && IndexOfKey(keep) >= 0)
        {
            heldKey = keep;
        }

        Show();
    }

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

    /// <summary>
    /// Places every item, in order: in its lane if it has been rendered, else in the one that is shortest there. When
    /// <see cref="CaptureAnchor"/> said what to keep still, every lane moves by the same amount, so what is on screen
    /// stays as it is: the lanes with less above the view get the difference as space above their first item. Items never
    /// seen go where that space gets smallest. O(n · lanes).
    /// </summary>
    private void Layout()
    {
        Array.Clear(laneHeight, 0, laneHeight.Length);
        foreach (var lane in byLane)
        {
            lane.Clear();
        }

        // The first item in order that is kept still: what comes before it can be new or never seen.
        var first = list.Count;
        var stillAt = new int[lanes];
        for (var l = 0; l < lanes; l++)
        {
            stillAt[l] = holding && still[l].Key is { } key ? IndexOfKey(key) : -1;
            if (stillAt[l] >= 0)
            {
                first = Math.Min(first, stillAt[l]);
            }
        }

        holding = first < list.Count;
        if (!holding)
        {
            first = 0;
        }

        // How far each lane's kept item moves down, before any space above the lane: starts at minus where it was, plus
        // the items seen above it, and grows with the unseen ones placed there.
        var moves = new double[lanes];
        for (var l = 0; l < lanes; l++)
        {
            moves[l] = holding ? -still[l].Top : 0;
        }

        for (var i = 0; i < list.Count; i++)
        {
            size[i] = SizeOf(i);
            laneAt[i] = laneOf.TryGetValue(keys[i], out var lane) ? lane : -1;
            if (laneAt[i] >= 0 && i < (stillAt[lane] >= 0 ? stillAt[lane] : first))
            {
                moves[lane] += size[i] + Gap;
            }
        }

        for (var i = 0; i < first; i++)
        {
            if (laneAt[i] < 0)
            {
                laneAt[i] = LowestOf(moves);
                moves[laneAt[i]] += size[i] + Gap;
            }

            Place(i);
        }

        shifted = holding ? HighestOf(moves) : 0;
        for (var l = 0; l < lanes; l++)
        {
            lead[l] = holding ? shifted - moves[l] : 0;
            laneHeight[l] += lead[l];
        }

        for (var i = 0; i < first; i++)
        {
            top[i] += lead[laneAt[i]];
        }

        for (var i = first; i < list.Count; i++)
        {
            if (laneAt[i] < 0)
            {
                laneAt[i] = LowestOf(laneHeight);
            }

            Place(i);
        }

        if (holding)
        {
            LevelLanes(stillAt);
        }

        holding = false;
        Array.Clear(still, 0, still.Length);
        height.Value = new Length(list.Count == 0 ? 0 : Math.Max(0, HighestOf(laneHeight) - Gap));
        layoutVersion.Value++;
    }

    private void Place(int index)
    {
        var lane = laneAt[index];
        top[index] = laneHeight[lane];
        laneHeight[lane] += size[index] + Gap;
        byLane[lane].Add(index);
    }

    // New items between the first kept item and another lane's went above that one: level the lanes for them too.
    private void LevelLanes(int[] stillAt)
    {
        var moves = new double[lanes];
        for (var l = 0; l < lanes; l++)
        {
            moves[l] = stillAt[l] >= 0 ? top[stillAt[l]] - still[l].Top : shifted;
        }

        var furthest = HighestOf(moves);
        if (furthest - moves[LowestOf(moves)] <= 0.01)
        {
            return;
        }

        var least = double.MaxValue;
        for (var l = 0; l < lanes; l++)
        {
            moves[l] = furthest - moves[l];
            least = Math.Min(least, lead[l] + moves[l]);
        }

        // At least one lane starts at the top.
        shifted = furthest - least;
        for (var l = 0; l < lanes; l++)
        {
            moves[l] -= least;
            lead[l] += moves[l];
            laneHeight[l] += moves[l];
        }

        for (var i = 0; i < list.Count; i++)
        {
            top[i] += moves[laneAt[i]];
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

    private static double HighestOf(double[] values)
    {
        var highest = values[0];
        foreach (var value in values)
        {
            highest = Math.Max(highest, value);
        }

        return highest;
    }

    // Lays everything out again, keeping the item at the top of the view where it is.
    private void Relayout()
    {
        CaptureAnchor();
        Layout();
        RestoreAnchor();
        Realign();
        Show();
    }

    // What the next layout keeps still: in each lane the item in view whose top is nearest the view's top. The view then
    // follows the one the eye is on, or, by AnchorMode, the edge it is held at.
    private void CaptureAnchor()
    {
        anchor = null;
        pin = VirtualAnchorMode.None;
        holding = false;
        if ((AnchorMode & VirtualAnchorMode.Start) != 0 && scrollTop <= EdgeSlack)
        {
            pin = VirtualAnchorMode.Start;
            return;
        }

        // No lane is known before the first layout and after the number of lanes changed: every item is placed anew.
        holding = laneOf.Count > 0;
        for (var l = 0; l < lanes; l++)
        {
            still[l] = (null, laneHeight[l], double.MaxValue);
        }

        // Nearest the view's top is what the eye is on (in lanes, the first item in order can start well above the view).
        // A measured one in preference: one still at its estimate (just added, say) is about to change size, and the items
        // above it in its lane with it, so holding it would let the rest move.
        var best = -1;
        var bestScore = double.MaxValue;
        foreach (var entry in rows.Peek())
        {
            var i = IndexOfKey(entry.Key);
            if (i < 0 || top[i] + size[i] <= scrollTop)
            {
                continue;
            }

            var score = Math.Abs(top[i] - scrollTop) + (IsMeasured(i) ? 0 : 1e9);
            if (score < bestScore)
            {
                best = i;
                bestScore = score;
            }

            if (holding && score < still[laneAt[i]].Score)
            {
                still[laneAt[i]] = (keys[i], top[i], score);
            }
        }

        if ((AnchorMode & VirtualAnchorMode.End) != 0 && list.Count > 0 && scrollTop + Viewport >= height.Peek().Px - EdgeSlack)
        {
            pin = VirtualAnchorMode.End;
            return;
        }

        if (heldKey is { } held && IndexOfKey(held) is var h && h >= 0)
        {
            best = h;
            if (holding)
            {
                still[laneAt[h]] = (held, top[h], 0);
            }
        }

        if (best >= 0)
        {
            anchor = (keys[best], scrollTop - top[best]);
        }
    }

    private bool IsMeasured(int index) =>
        measured.TryGetValue(keys[index], out var m) && Math.Abs(m.Width - LaneWidth) <= 0.5;

    private void RestoreAnchor()
    {
        if (pin != VirtualAnchorMode.None)
        {
            var edge = pin == VirtualAnchorMode.Start ? 0 : Math.Max(0, height.Peek().Px - Viewport);
            pin = VirtualAnchorMode.None;
            if (Math.Abs(edge - scrollTop) > 0.01)
            {
                scrollTop = edge;
                scrollPending = scrollAbsolute = true;
            }

            return;
        }

        if (anchor is not { } a)
        {
            return;
        }

        anchor = null;
        var index = IndexOfKey(a.Key);
        if (index >= 0)
        {
            MoveTo(top[index] + a.Shift);
        }
        else
        {
            // It left the list: the lanes that still have the item they kept say where the view goes, and no further than
            // the end, where the browser would stop it.
            MoveTo(Math.Min(scrollTop + shifted, height.Peek().Px - Viewport));
            scrollAbsolute = scrollPending;
        }
    }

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
        var target = Math.Max(0, Math.Min(top[index], height.Peek().Px - Viewport));
        if (Math.Abs(target - scrollTop) > 0.01)
        {
            scrollTop = target;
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
        if (heldKey is { } held && IndexOfKey(held) is var h && h >= 0
            && (top[h] + size[h] < scrollTop - EdgeSlack || top[h] > scrollTop + Viewport + EdgeSlack))
        {
            heldKey = null;
        }

        Show();
    }

    private void Measured(object key, Rect rect)
    {
        if (IndexOfKey(key) < 0 || rect.Height <= 0)
        {
            return;
        }

        if (measured.TryGetValue(key, out var old) && Math.Abs(old.Size - rect.Height) < 0.01 && Math.Abs(old.Width - rect.Width) <= 0.5)
        {
            return;
        }

        measured[key] = (rect.Height, rect.Width);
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

    /// <summary>Shows the items that meet the view plus overscan: O(lanes · log n + rendered).</summary>
    private void Show()
    {
        var from = scrollTop - Overscan;
        var to = scrollTop + Viewport + Overscan;
        var picked = pickedBuffer;
        picked.Clear();
        foreach (var lane in byLane)
        {
            // Tops rise along a lane: the first item that ends below `from`, by binary search.
            int lo = 0, hi = lane.Count;
            while (lo < hi)
            {
                var mid = (lo + hi) >> 1;
                if (top[lane[mid]] + size[lane[mid]] < from)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            for (var k = lo; k < lane.Count && top[lane[k]] <= to; k++)
            {
                picked.Add(lane[k]);
            }
        }

        if (focusedKey is { } focused && IndexOfKey(focused) is var f && f >= 0 && !picked.Contains(f))
        {
            picked.Add(f);
        }

        picked.Sort();
        foreach (var i in picked)
        {
            laneOf.TryAdd(keys[i], laneAt[i]);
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
        var index = IndexAt(key);
        return index >= 0 ? laneAt[index] : -1;
    }

    private string PlaceStyle(object key)
    {
        var index = IndexAt(key);
        if (index < 0)
        {
            // A tile whose item has left the list, until it goes: hidden as the list's kept rows are, taking no room.
            return VirtualListCore.KeptStyle;
        }

        var w = LaneWidth;
        // From the start side: lanes run right to left on a right-to-left page, as its text does.
        return "position:absolute;box-sizing:border-box;inset-inline-start:" + Css.Px(laneAt[index] * (w + Gap)) + ";top:" + Css.Px(top[index])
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
