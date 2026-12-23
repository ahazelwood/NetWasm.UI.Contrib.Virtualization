using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace NwUi.Contrib.Virtual;

/// <summary>
/// The logic of <see cref="VirtualMasonry{T}"/>, over items as objects: one copy serves every item type, and
/// <see cref="VirtualMasonry{T}"/> only converts.
/// </summary>
internal sealed class MasonryCore : Component
{
    private const int MaxRealigns = 16;
    private const double EdgeSlack = 2;

    private readonly Dictionary<object, int> indexOf = new();
    private readonly Dictionary<object, int> laneOf = new();
    private readonly Dictionary<object, (double Size, double Width)> measured = new();
    private readonly Signal<IReadOnlyList<Entry>> rows = new(Array.Empty<Entry>());
    private readonly Signal<int> layoutVersion = new(0);
    private readonly Signal<double> height = new(0);
    private readonly List<(bool Relative, double Y)> scrollWrites = new();
    private readonly Signal<int> scrollVersion = new(0);

    private ItemSource list = ItemSource.Empty;
    private object[] keys = Array.Empty<object>();
    private int[] laneAt = Array.Empty<int>();
    private double[] top = Array.Empty<double>();
    private double[] size = Array.Empty<double>();
    private List<int>[] byLane = Array.Empty<List<int>>();
    private double[] laneHeight = Array.Empty<double>();
    private int lanes = 1;
    private double width = -1;
    private double viewport = -1;
    private double scrollTop;
    private Element? scroller;
    private BoundedLoader? nearEnd;
    private int nearEndFrom = -1;
    private int exhaustedAt = -1;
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
    public double ContentHeight => height.Peek();

    /// <summary>The loader behind <see cref="OnNearEnd"/>, or null without it.</summary>
    public BoundedLoader? NearEndLoader => nearEnd;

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
        AlignTo(index);
        Show();
    }

    protected override Node Build()
    {
        var items = Items ?? throw new InvalidOperationException("Set Items.");
        if (OnNearEnd is { } onNearEnd)
        {
            nearEnd = new BoundedLoader(onNearEnd, NearEndLoaded, MaxAttempts, RetryDelayMs);
        }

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
            Attr("role", "feed"),
            Attr("aria-busy", () => nearEnd?.State is LoadState.Loading or LoadState.Waiting ? "true" : "false"),
            Label is { } label ? Attr("aria-label", label) : Spread(),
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
                    ScrollToIndex,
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
                Style(() => "position:relative;height:" + Px(height.Value)),
                new For<Entry, object>(() => rows.Value, e => e.Key, RenderItem)),
            When(() => nearEnd?.State == LoadState.Failed, () => Div(
                Attr("data-load-error", string.Empty),
                Attr("role", "alert"),
                Span("Couldn't load more items. "),
                Button(Type("button"), OnClick(() => nearEnd!.Retry()), "Retry"))));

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
            nearEnd?.Dispose();
        });

        return element;
    }

    private double Viewport => viewport > 0 ? viewport : InitialViewport;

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

    /// <summary>Places every item, in order: in its lane if it has one, else in the shortest. O(n · lanes).</summary>
    private void Layout()
    {
        Array.Clear(laneHeight, 0, laneHeight.Length);
        foreach (var lane in byLane)
        {
            lane.Clear();
        }

        for (var i = 0; i < list.Count; i++)
        {
            var key = keys[i];
            if (!laneOf.TryGetValue(key, out var lane) || lane >= lanes)
            {
                lane = 0;
                for (var l = 1; l < lanes; l++)
                {
                    if (laneHeight[l] < laneHeight[lane])
                    {
                        lane = l;
                    }
                }

                laneOf[key] = lane;
            }

            laneAt[i] = lane;
            top[i] = laneHeight[lane];
            size[i] = SizeOf(i);
            laneHeight[lane] += size[i] + Gap;
            byLane[lane].Add(i);
        }

        var tallest = 0.0;
        foreach (var h in laneHeight)
        {
            tallest = Math.Max(tallest, h);
        }

        height.Value = list.Count == 0 ? 0 : Math.Max(0, tallest - Gap);
        layoutVersion.Value++;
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

    // The first item, in order, still in view at its top: where it is after a layout says where the view goes. Or, by
    // AnchorMode, the edge the view is held at.
    private void CaptureAnchor()
    {
        anchor = null;
        pin = VirtualAnchorMode.None;
        if ((AnchorMode & VirtualAnchorMode.Start) != 0 && scrollTop <= EdgeSlack)
        {
            pin = VirtualAnchorMode.Start;
            return;
        }

        if ((AnchorMode & VirtualAnchorMode.End) != 0 && list.Count > 0 && scrollTop + Viewport >= height.Peek() - EdgeSlack)
        {
            pin = VirtualAnchorMode.End;
            return;
        }

        if (heldKey is { } held && IndexOfKey(held) is var h && h >= 0)
        {
            anchor = (held, scrollTop - top[h]);
            return;
        }

        // The item in view whose top is nearest the view's top: what the eye is on (in lanes, the first item in order
        // can start well above the view). A measured one in preference: one still at its estimate (just added, say) is
        // about to change size, and the items above it in its lane with it, so holding it would let the rest move.
        int best = -1;
        var bestMeasured = false;
        var bestDistance = double.MaxValue;
        foreach (var entry in rows.Peek())
        {
            var i = IndexOfKey(entry.Key);
            if (i < 0 || i >= list.Count || top[i] + size[i] <= scrollTop)
            {
                continue;
            }

            var measuredNow = IsMeasured(i);
            var distance = Math.Abs(top[i] - scrollTop);
            if ((measuredNow && !bestMeasured) || (measuredNow == bestMeasured && distance < bestDistance))
            {
                best = i;
                bestMeasured = measuredNow;
                bestDistance = distance;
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
            var edge = pin == VirtualAnchorMode.Start ? 0 : Math.Max(0, height.Peek() - Viewport);
            pin = VirtualAnchorMode.None;
            if (Math.Abs(edge - scrollTop) > 0.01)
            {
                scrollWrites.Add((false, edge));
                scrollTop = edge;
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
            var next = Math.Max(0, top[index] + a.Shift);
            if (Math.Abs(next - scrollTop) > 0.01)
            {
                scrollWrites.Add((true, next - scrollTop));
                scrollTop = next;
            }
        }
    }

    private void AlignTo(int index)
    {
        var target = Math.Max(0, Math.Min(top[index], height.Peek() - Viewport));
        if (Math.Abs(target - scrollTop) > 0.01)
        {
            scrollWrites.Add((false, target));
            scrollTop = target;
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
    }

    private void OnScroll(DomEvent e)
    {
        if (e.Scroll is not { } at)
        {
            return;
        }

        scrollTop = at.Top;
        if (at.ClientHeight > 0)
        {
            viewport = at.ClientHeight;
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

        CheckNearEnd();
        if (scrollWrites.Count > 0)
        {
            scrollVersion.Value++;
        }
    }

    private void SendScrollWrites()
    {
        foreach (var (relative, y) in scrollWrites)
        {
            if (relative)
            {
                scroller?.ScrollBy(0, y);
            }
            else
            {
                scroller?.ScrollTo(0, y);
            }
        }

        scrollWrites.Clear();
    }

    private void CheckNearEnd()
    {
        if (nearEnd is null || HydrationData.IsServerRendering || nearEnd.State != LoadState.Idle)
        {
            return;
        }

        if (exhaustedAt == list.Count || (HasMore is { } more && !more()))
        {
            return;
        }

        // The shortest lane runs out first: that is where the gap would show.
        var shortest = double.MaxValue;
        foreach (var h in laneHeight)
        {
            shortest = Math.Min(shortest, h);
        }

        if (list.Count > 0 && shortest - (scrollTop + Viewport) > NearEndThreshold)
        {
            return;
        }

        nearEndFrom = list.Count;
        nearEnd.Start();
    }

    private void NearEndLoaded()
    {
        if (list.Count == nearEndFrom)
        {
            exhaustedAt = list.Count;
        }

        Show();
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
        return "position:absolute;box-sizing:border-box;inset-inline-start:" + Px(laneAt[index] * (w + Gap)) + ";top:" + Px(top[index])
            + ";width:" + Px(w);
    }

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Px(double px) => px.ToString("0.###", CultureInfo.InvariantCulture) + "px";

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

        public override bool Equals(object? obj) => obj is Entry other && Equals(other);

        public override int GetHashCode() => Key.GetHashCode();
    }
}
