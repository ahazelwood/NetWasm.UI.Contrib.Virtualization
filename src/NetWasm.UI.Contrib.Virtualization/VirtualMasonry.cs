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
/// A masonry layout that renders only the items in view: items of different heights in equal columns (lanes), each
/// item going to the lane that is shortest when it is placed, as on a board of pictures.
/// </summary>
/// <remarks>
/// <para>
/// The element is its own scroller: give it a height. Items are placed absolutely, measured as they render, and laid
/// out again once per update after measurements arrive. Only those around the view have a place, so scrolling and
/// measuring cost what is on the page, however many items there are. An item keeps its lane once rendered, so items
/// don't jump between lanes as sizes settle; a change in the number of lanes places them all again.
/// </para>
/// <para>
/// What is on screen stays still when items above it change size or are added before it. Items are
/// <c>&lt;article&gt;</c>s of a <c>role="feed"</c> element in index order, so the reading order is the items' order.
/// </para>
/// </remarks>
public sealed class VirtualMasonry<T> : Component
{
    // Everything but the conversions lives in the core, compiled once for all item types.
    private readonly MasonryCore core = new();
    private Func<IReadOnlyList<T>>? items;
    private Func<T, object>? key;
    private Func<T, double>? estimatedSize;
    private Slot<T>? item;

    /// <summary>The items (read in a tracked scope: a new list updates the view).</summary>
    public Func<IReadOnlyList<T>>? Items
    {
        get => items;
        set
        {
            items = value;
            core.Items = value is null ? null : () => new ListSource<T>(value(), key, estimatedSize, null);
        }
    }

    /// <summary>An item's identity; defaults to the item itself. An item keeps its lane and measured size by its key.</summary>
    public Func<T, object>? Key
    {
        get => key;
        set => key = value;
    }

    /// <summary>The number of lanes; 0 (the default) for as many as fit at <see cref="MinLaneWidth"/>.</summary>
    public int Lanes
    {
        get => core.Lanes;
        set => core.Lanes = value;
    }

    /// <summary>The narrowest a lane gets when <see cref="Lanes"/> is 0, in pixels.</summary>
    public double MinLaneWidth
    {
        get => core.MinLaneWidth;
        set => core.MinLaneWidth = value;
    }

    /// <summary>Space between lanes and between items in a lane, in pixels.</summary>
    public double Gap
    {
        get => core.Gap;
        set => core.Gap = value;
    }

    /// <summary>An item's height before it is measured. Defaults to <see cref="DefaultSize"/>.</summary>
    public Func<T, double>? EstimatedSize
    {
        get => estimatedSize;
        set => estimatedSize = value;
    }

    /// <summary>The estimated height of an item without <see cref="EstimatedSize"/>.</summary>
    public double DefaultSize
    {
        get => core.DefaultSize;
        set => core.DefaultSize = value;
    }

    /// <summary>How many pixels beyond each edge of the viewport are rendered.</summary>
    public double Overscan
    {
        get => core.Overscan;
        set => core.Overscan = value;
    }

    /// <summary>The width assumed before the element is measured, and on the server.</summary>
    public double InitialWidth
    {
        get => core.InitialWidth;
        set => core.InitialWidth = value;
    }

    /// <summary>The viewport height assumed before the element is measured, and on the server.</summary>
    public double InitialViewport
    {
        get => core.InitialViewport;
        set => core.InitialViewport = value;
    }

    /// <summary>An item's content.</summary>
    public Slot<T>? Item
    {
        get => item;
        set
        {
            item = value;
            core.Item = value is null ? null : o => value.With((T)o!);
        }
    }

    /// <summary>
    /// What stays still when items change or settle: by default what is on screen; <see cref="VirtualAnchorMode.Start"/>
    /// keeps a view at the top there, and <see cref="VirtualAnchorMode.End"/> keeps a view at the bottom there. Read at
    /// each change, so it may be set later.
    /// </summary>
    public VirtualAnchorMode AnchorMode
    {
        get => core.AnchorMode;
        set => core.AnchorMode = value;
    }

    /// <summary>The feed's accessible name (<c>aria-label</c>).</summary>
    public string? Label
    {
        get => core.Label;
        set => core.Label = value;
    }

    /// <summary>
    /// The feed's keys (WAI-ARIA APG): Page Down and Page Up move focus to the next and previous article, from the one
    /// that has focus or holds it. On by default; turn it off when articles hold controls that use those keys, such as a
    /// text area.
    /// </summary>
    public bool FeedKeys
    {
        get => core.FeedKeys;
        set => core.FeedKeys = value;
    }

    /// <summary>
    /// Where Ctrl+Home moves focus out of the feed: this element, or its first focusable descendant (an element before
    /// the feed, such as a heading with <c>tabindex="-1"</c> or a toolbar). Without one, Ctrl+Home keeps its usual action.
    /// Read when the feed is built.
    /// </summary>
    public Element? BeforeFeed
    {
        get => core.BeforeFeed;
        set => core.BeforeFeed = value;
    }

    /// <summary>Like <see cref="BeforeFeed"/>, for Ctrl+End and an element after the feed.</summary>
    public Element? AfterFeed
    {
        get => core.AfterFeed;
        set => core.AfterFeed = value;
    }

    /// <summary>Called when the bottom of the shortest lane comes within <see cref="NearEndThreshold"/> pixels.</summary>
    public Func<CancellationToken, Task>? OnNearEnd
    {
        get => core.OnNearEnd;
        set
        {
            core.OnNearEnd = value;

            // Made only here: an app that never sets this doesn't ship the loader.
            core.NearEnd = value is null ? null : new NearEndLoads(core);
        }
    }

    /// <summary>
    /// Shown after the items when <see cref="OnNearEnd"/> failed every attempt; it gets the loader, whose
    /// <see cref="BoundedLoader.Retry"/> starts over. A default row in English with a Retry button when not set.
    /// </summary>
    public Slot<BoundedLoader>? LoadError
    {
        get => core.LoadError;
        set => core.LoadError = value;
    }

    /// <summary>How close to the end, in pixels, <see cref="OnNearEnd"/> is called.</summary>
    public double NearEndThreshold
    {
        get => core.NearEndThreshold;
        set => core.NearEndThreshold = value;
    }

    /// <summary>False once there is nothing more to load.</summary>
    public Func<bool>? HasMore
    {
        get => core.HasMore;
        set => core.HasMore = value;
    }

    /// <summary>The most attempts for one load, the first included.</summary>
    public int MaxAttempts
    {
        get => core.MaxAttempts;
        set => core.MaxAttempts = value;
    }

    /// <summary>The delay before the first retry of a failed load; each later one doubles it.</summary>
    public int RetryDelayMs
    {
        get => core.RetryDelayMs;
        set => core.RetryDelayMs = value;
    }

    /// <summary>The number of lanes now.</summary>
    public int LaneCount => core.LaneCount;

    /// <summary>The number of items.</summary>
    public int Count => core.Count;

    /// <summary>The indexes of the items rendered now, in order.</summary>
    public IReadOnlyList<int> Rendered => core.Rendered;

    /// <summary>The height of the content: the tallest lane.</summary>
    public double ContentHeight => core.ContentHeight;

    /// <summary>The loader behind <see cref="OnNearEnd"/>, or null without it.</summary>
    public BoundedLoader? NearEndLoader => core.NearEndLoader;

    /// <summary>Where item <paramref name="index"/> is: its lane and its top, in pixels from the content's top.</summary>
    public (int Lane, double Top) PlaceOf(int index) => core.PlaceOf(index);

    /// <summary>
    /// Scrolls so item <paramref name="index"/> is at the top of the view, held there as sizes settle. With
    /// <see cref="VirtualAnchorMode.End"/>, the last item takes the view to the end of the longest lane.
    /// </summary>
    public void ScrollToIndex(int index) => core.ScrollToIndex(index);

    protected override Node Build()
    {
        core.Attributes = Attributes;
        return core.Render();
    }
}
