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
/// The logic of <see cref="VirtualList{T}"/>, over items as objects: one copy of it serves every item type (generic code
/// is compiled once per type argument), and <see cref="VirtualList{T}"/> only converts.
/// </summary>
internal sealed class VirtualListCore : Component
{
    // A row kept for its focus while it is out of the window: in the document (focus and the accessibility tree keep it)
    // but clipped to nothing at the start of the content, the usual visually-hidden box. It takes no room and adds no
    // scrollable space, in either reading direction, where a box parked far off one side would add it in the other.
    internal const string KeptStyle =
        "position:absolute;top:0;inset-inline-start:0;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);white-space:nowrap";

    // How close to an edge, in pixels, still counts as being at it (scroll positions are fractional).
    private const double EdgeSlack = 2;

    private readonly SizeIndex sizes = new();
    private readonly Dictionary<object, int> indexOf = new();
    private readonly Dictionary<object, Measure> measured = new();
    private readonly Signal<ItemRange> window = new(ItemRange.Empty);
    private readonly Signal<double> topSpace = new(0);
    private readonly Signal<double> bottomSpace = new(0);
    private readonly Signal<int> version = new(0);
    private readonly Signal<IReadOnlyList<Entry>> rows = new(Array.Empty<Entry>());

    private object[] keys = Array.Empty<object>();
    private ItemSource list = ItemSource.Empty;



    private Element? scroller;
    // Where the view's top is, from the top of the first row (negative while a header, or in page mode the content
    // above the list, is in view). Scroll writes and reads convert with origin: where the first row starts in the
    // scroller's own coordinates (the page's, with ScrollsWithPage).
    private double scrollTop;
    private double origin;
    private double headerHeight;
    private double footerHeight;
    private double pageTop;
    private bool pageScrolled;
    private bool userInput;
    private double viewport = -1;
    private double rowWidth = -1;
    private bool atStart = true;
    private bool atEnd;
    private bool initialPending;
    private object? focusedKey;

    // The item a list change kept still, until the user's next input: rows above it that settle their sizes move the
    // view with them, also those in view. Without it, rows added between the view's top and that item (above a list in
    // the page, or under a header) would grow downwards and push it away.
    private object? heldKey;

    // Scroll writes wait for the spacers and rows they depend on: sent before them, a scroll past the old end would be
    // cut short by the browser. Update bumps the version after setting those, so the effect that sends these runs after
    // theirs in the same flush.
    private readonly List<(bool Relative, double Y)> scrollWrites = new();
    private readonly Signal<int> scrollVersion = new(0);

    // After ScrollToIndex: the item and alignment asked for, applied again as sizes around it arrive, since the first
    // try used estimates. Dropped when the user scrolls, or after MaxRealigns, so it can't chase sizes forever.
    private const int MaxRealigns = 16;
    private (object Key, ScrollAlign Align)? aligning;
    private int realigns;
    private ItemRange reported = ItemRange.Empty;
    private (bool Start, bool End) reportedEdges = (true, false);
    private (ItemRange Window, int Kept, int Version, bool Seeking) shown = (ItemRange.Empty, -1, -1, false);

    // IsScrolling and scroll seeking: the distance scrolled is sampled once per ScrollIdleMs by one timer at a time, so
    // a scroll event costs no timer, and the speed needs no clock (the test host's fake time drives it the same way).
    private readonly Signal<bool> scrolling = new(false);
    private IDisposable? scrollTimer;
    private double sampleTop;
    private int scrollEvents;
    private bool seeking;

    // Measurements arrive one row at a time: the window is worked out once they are all in, once per update.
    private bool updateQueued;
    private bool disposed;
    private Action? runQueuedUpdate;

    // Set by a row's focusin, read by the list's own focusin for the same event (which reaches the row first): focus
    // that lands in the list outside any row lets the kept row go.
    private bool rowTookFocus;


    private bool restorePending;

    /// <summary>The items, for a list held in memory (read in a tracked scope: a new list updates the view).</summary>
    public Func<ItemSource>? Items { get; set; }

    /// <summary>Loads the items a page at a time instead of <see cref="Items"/>, for remote or very large lists.</summary>
    // Paged items, when ItemsProvider is set: made only by its setter (see GroupFeature), so an app with its items in
    // memory doesn't ship the paging, the loaders or their async code.
    public PageFeature? Paged { get; set; }

    /// <summary>The page size for <c>ItemsProvider</c>.</summary>
    public int PageSize { get; set; } = 50;

    // A Key is set: paged rows are keyed by item, not index. (The key itself is read through the ItemSource.)
    public bool HasKey { get; set; }

    /// <summary>The estimated size of an item without <c>EstimatedSize</c>, or not yet loaded (Blazor's <c>ItemSize</c>).</summary>
    public double DefaultSize { get; set; } = 120;

    /// <summary>How many pixels beyond each edge of the viewport are rendered.</summary>
    public double Overscan { get; set; } = 600;

    /// <summary>How many items beyond <see cref="Overscan"/> are rendered on each side (Blazor's <c>OverscanCount</c>).</summary>
    public int OverscanCount { get; set; }

    /// <summary>The most rows rendered at once, 0 for no limit; the rows nearest the view are kept.</summary>
    public int MaxItemCount { get; set; }

    /// <summary>The viewport height assumed before the list is measured, and on the server.</summary>
    public double InitialViewport { get; set; } = 800;

    /// <summary>The item to show at the top once the list is in the browser (Blazor's <c>InitialItemIndex</c>).</summary>
    public int InitialItemIndex { get; set; }

    /// <summary>
    /// What stays still when items change: by default what is on screen. <see cref="VirtualAnchorMode.Start"/> keeps a
    /// view at the start of the list there (new items added at the top come into view), and
    /// <see cref="VirtualAnchorMode.End"/> keeps a view at the end there (a chat or a log). Read whenever items change,
    /// so it may be set later.
    /// </summary>
    public VirtualAnchorMode AnchorMode { get; set; }

    /// <summary>
    /// Scrolls with the page instead of in its own scroller (react-virtuoso's <c>useWindowScroll</c>): the list takes
    /// the height of its items, and the window's scroll position and height decide what is rendered. Each scroll reads
    /// the list's place on the page once, so content above it may change size or move.
    /// </summary>
    public bool ScrollsWithPage { get; set; }

    /// <summary>A feed of articles (the default) or the rows of a table.</summary>
    public VirtualLayout Layout { get; set; }

    /// <summary>
    /// Down (the default) or sideways: <see cref="VirtualOrientation.Horizontal"/> lays the items out in a row that
    /// scrolls horizontally, each as wide as its content. Not with <see cref="VirtualLayout.Table"/> or
    /// <see cref="ScrollsWithPage"/>.
    /// </summary>
    public VirtualOrientation Orientation { get; set; }

    /// <summary>Space between items, in pixels (a margin before each item but the first). Not with a table.</summary>
    public double Gap { get; set; }

    /// <summary>
    /// Space at the start of the view that <see cref="ScrollToIndex"/> keeps clear, in pixels: the height of a sticky
    /// header or toolbar over the list's top, so the item lands below it (CSS <c>scroll-padding-top</c>).
    /// </summary>
    public double ScrollPaddingStart { get; set; }

    /// <summary>Space at the end of the view that <see cref="ScrollToIndex"/> keeps clear, in pixels.</summary>
    public double ScrollPaddingEnd { get; set; }

    // Sticky group headers, when IsGroupHeader is set: made only by its setter, and called only through
    // GroupFeature, so an app that never sets it doesn't ship the code (or SortedSet).
    public GroupFeature? Groups { get; set; }

    private bool HasGroupHeaders => Groups is not null;

    /// <summary>How far from the top of the view, in pixels, group headers stick (below a sticky toolbar).</summary>
    public double StickyOffset { get; set; }

    /// <summary>
    /// Shown instead of an item's row while the list is scrolled faster than <see cref="ScrollSeekVelocity"/> (a fling,
    /// a scrollbar drag): a light placeholder of the item's known size, so fast scrolling doesn't build rows nobody
    /// reads. It gets the item's index. Off when not set (react-virtuoso's <c>scrollSeekConfiguration</c>).
    /// </summary>
    public Slot<int>? ScrollSeekPlaceholder { get; set; }

    /// <summary>
    /// The speed, in pixels per second, above which <see cref="ScrollSeekPlaceholder"/> is shown; rows come back once the
    /// speed drops below a quarter of it, or scrolling stops.
    /// </summary>
    public double ScrollSeekVelocity { get; set; } = 4000;

    /// <summary>
    /// How long, in milliseconds, the list goes without a scroll event before <see cref="IsScrolling"/> is false again;
    /// also the span the scroll speed is measured over.
    /// </summary>
    public int ScrollIdleMs { get; set; } = 150;

    /// <summary>
    /// What <see cref="GetState"/> saved: the list starts with those sizes, and with the item that was at the top of
    /// the view where it was (instead of <see cref="InitialItemIndex"/>), as long as that item is still in the list.
    /// </summary>
    public VirtualListState? InitialState { get; set; }

    // For VirtualGrid: a row is a line of items, each its own article, so the row itself is only layout.
    internal bool PlainRows { get; set; }

    // The item at the top of the view.
    internal int TopIndex => sizes.Count == 0 ? -1 : sizes.IndexAt(Math.Max(0, scrollTop));

    /// <summary>The tag of the two spacers; defaults to <c>div</c>, or <c>tr</c> in a table (Blazor's <c>SpacerElement</c>).</summary>
    public string? SpacerElement { get; set; }

    /// <summary>The tag of a row; defaults to <c>article</c>, or <c>tr</c> in a table.</summary>
    public string? ItemElement { get; set; }

    /// <summary>With <see cref="VirtualLayout.Table"/>: the content of the table's <c>&lt;thead&gt;</c>.</summary>
    public Slot? TableHeader { get; set; }

    /// <summary>A row's content.</summary>
    public Func<object?, Content>? Row { get; set; }

    /// <summary>What a row shows while its item loads (<c>ItemsProvider</c>); it gets the item's index.</summary>
    public Slot<int>? Placeholder { get; set; }

    /// <summary>Shown when the list has no items (Blazor's <c>EmptyContent</c>).</summary>
    public Slot? EmptyContent { get; set; }

    /// <summary>
    /// Shown after the rows when <see cref="OnNearEnd"/> failed every attempt; it gets the loader, whose
    /// <see cref="BoundedLoader.Retry"/> starts over. A default row with a Retry button when not set.
    /// </summary>
    public Slot<BoundedLoader>? LoadError { get; set; }

    /// <summary>Called when the end of the list comes within <see cref="NearEndThreshold"/> pixels, to load more.</summary>
    public Func<CancellationToken, Task>? OnNearEnd { get; set; }

    // Loading more near the end, when OnNearEnd is set: made only by its setter (see GroupFeature), so an app without
    // it doesn't ship the loader, its retries or its error row.
    public NearEndFeature? NearEnd { get; set; }

    /// <summary>How close to the end, in pixels, <see cref="OnNearEnd"/> is called.</summary>
    public double NearEndThreshold { get; set; } = 800;

    /// <summary>False once there is nothing more to load: <see cref="OnNearEnd"/> isn't called, and the size is known.</summary>
    public Func<bool>? HasMore { get; set; }

    /// <summary>The most attempts for one load (<see cref="OnNearEnd"/>, a page), the first included.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>The delay before the first retry of a failed load; each later one doubles it.</summary>
    public int RetryDelayMs { get; set; } = 500;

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

    /// <summary>Content before the rows, inside the scroller, that scrolls with them (a title).</summary>
    public Slot? Header { get; set; }

    /// <summary>Content after the rows, inside the scroller (a "loading more" line, an end-of-feed note).</summary>
    public Slot? Footer { get; set; }

    /// <summary>Called when the rendered window changes, with the new one (for prefetching, analytics, a position label).</summary>
    public Action<ItemRange>? OnRangeChanged { get; set; }

    /// <summary>Called when the view reaches or leaves an edge: whether it is at the start, and at the end.</summary>
    public Action<bool, bool>? OnEdgesChanged { get; set; }

    /// <summary>The indexes rendered now, overscan included (a tracked read).</summary>
    public ItemRange Window => window.Value;

    /// <summary>The number of items (in <c>ItemsProvider</c> mode, 0 until the first page arrives).</summary>
    public int Count => Paged is { } paged ? Math.Max(paged.Total, 0) : list.Count;

    /// <summary>The sizes, measured or estimated: for diagnostics and tests.</summary>
    public SizeIndex Sizes => sizes;

    /// <summary>The loader behind <see cref="OnNearEnd"/>, or null without it.</summary>
    public BoundedLoader? NearEndLoader => NearEnd?.Loader;

    /// <summary>True while the view is at the start of the list.</summary>
    public bool IsAtStart => atStart;

    /// <summary>True while the view is at the end of the list.</summary>
    public bool IsAtEnd => atEnd;

    /// <summary>True while the list is being scrolled, until <see cref="ScrollIdleMs"/> pass without a scroll (a tracked read).</summary>
    public bool IsScrolling => scrolling.Value;

    /// <summary>True while rows are replaced by <see cref="ScrollSeekPlaceholder"/>.</summary>
    public bool IsSeeking => seeking;

    /// <summary>
    /// The list as the user sees it now: the measured sizes, and which item is at the top of the view and how far into
    /// it. Pass it to <see cref="InitialState"/> of a new list over the same items (after navigating back) to show it as
    /// it was. Keys are kept as they are, so it is for the app's lifetime, not for storage.
    /// </summary>
    public VirtualListState GetState()
    {
        var sizesNow = new (object Key, double Size, double Width)[measured.Count];
        var i = 0;
        foreach (var entry in measured)
        {
            sizesNow[i++] = (entry.Key, entry.Value.Size, entry.Value.Width);
        }

        object? topKey = null;
        double topOffset = 0;
        if (CaptureAnchor() is { } anchor)
        {
            foreach (var (key, shift) in anchor.Candidates)
            {
                if (key is not PlaceholderKey)
                {
                    topKey = key;
                    topOffset = shift;
                    break;
                }
            }
        }

        return new VirtualListState(topKey, topOffset, sizesNow);
    }

    /// <summary>Scrolls so that item <paramref name="index"/> is at the start, center or end of the view.</summary>
    /// <remarks>
    /// The index is in the list as the view has it. Right after changing <see cref="Items"/>, the view gets the new list
    /// when the change is rendered: jump from <c>Scheduler.AfterFlush</c> to an index of the new list.
    /// </remarks>
    public void ScrollToIndex(int index, ScrollAlign align = ScrollAlign.Start)
    {
        if ((uint)index >= (uint)Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        aligning = (KeyAt(index), align);
        heldKey = null;
        realigns = 0;
        AlignTo(index, align);
        Update();
    }

    private bool AlignTo(int index, ScrollAlign align)
    {
        // The first item at the start: the very top, so a header shows too.
        // Scroll padding narrows the view the item is aligned in, and moves it down by the padding at the start.
        var clear = Math.Max(1, Viewport - ScrollPaddingStart - ScrollPaddingEnd);
        var top = index == 0 && align == ScrollAlign.Start
            ? StartTop
            : Math.Max(StartTop, Math.Min(VirtualWindow.ScrollTopFor(sizes, index, clear, align) - ScrollPaddingStart, MaxScrollTop));
        var moved = Math.Abs(top - scrollTop) > 0.01;
        if (moved)
        {
            WriteScroll(relative: false, top);
            scrollTop = top;
        }

        TrackEdges();
        return moved;
    }

    private void Realign()
    {
        if (aligning is not { } target)
        {
            return;
        }

        var index = IndexOfKey(target.Key);
        if (index < 0 || realigns >= MaxRealigns)
        {
            aligning = null;
            return;
        }

        if (AlignTo(index, target.Align))
        {
            realigns++;
        }
    }

    /// <summary>Scrolls to the item with <paramref name="key"/>; false when there is none.</summary>
    public bool ScrollToKey(object key, ScrollAlign align = ScrollAlign.Start)
    {
        var index = IndexOfKey(key);
        if (index < 0)
        {
            return false;
        }

        ScrollToIndex(index, align);
        return true;
    }

    /// <summary>
    /// Reads the items again: the list of <see cref="Items"/> (for a list changed in place), or the pages of
    /// <c>ItemsProvider</c>, which are loaded again around the view (Blazor's <c>RefreshDataAsync</c>).
    /// </summary>
    public void Refresh()
    {
        if (Paged is { } paged)
        {
            paged.Refresh();
        }
        else if (Items is { } items)
        {
            Scheduler.Untracked(() => SetList(items()));
        }
    }

    protected override Node Build()
    {
        if ((Items is null) == (Paged is null))
        {
            throw new InvalidOperationException("Set one of Items and ItemsProvider.");
        }

        // Made now, not by the setter: the attempts and the delay may be set after OnNearEnd.
        NearEnd?.Prepare();

        var table = Layout == VirtualLayout.Table;
        if (Horizontal && (table || ScrollsWithPage))
        {
            throw new InvalidOperationException("A horizontal list can't be a table or scroll with the page.");
        }

        if (table && (Gap > 0 || HasGroupHeaders))
        {
            throw new InvalidOperationException("A table's rows have no Gap or sticky group headers.");
        }

        atEnd = (AnchorMode & VirtualAnchorMode.End) != 0;
        initialPending = InitialItemIndex > 0;
        if (InitialState is { } state)
        {
            foreach (var (key, size, width) in state.Sizes)
            {
                measured[key] = new Measure(size, width);
            }

            restorePending = state.TopKey is not null;
        }

        // Before the DOM, so the first window renders in the same pass.
        if (Items is { } items)
        {
            _ = new Effect(() =>
            {
                var next = items();
                // Read here, tracked: a list that tracks its own reads (an observable list kept in a model, returned
                // by a getter that reads nothing reactive) then updates the view when it changes in place. A plain
                // list tracks nothing, so this costs it one call.
                _ = next.Count;
                Scheduler.Untracked(() => SetList(next));
            });
        }

        var spacerTag = SpacerElement ?? (table ? "tr" : "div");
        var content = new Content[]
        {
            topSpacer = El(spacerTag, Attr("data-spacer", "top"), Attr("aria-hidden", "true"), Style(() => SpacerStyle(topSpace.Value))),
            Groups is { } groups ? groups.Render() : Spread(),
            new For<Entry, object>(() => rows.Value, e => e.Key, RenderRow),
            El(spacerTag, Attr("data-spacer", "bottom"), Attr("aria-hidden", "true"), Style(() => SpacerStyle(bottomSpace.Value))),
        };

        Content body = table
            ? El(
                "table",
                Attr("aria-rowcount", () => { _ = version.Value; return Format(Count + (TableHeader is null ? 0 : 1)); }),
                TableHeader is { } header ? El("thead", header) : Spread(),
                El("tbody", content))
            : Spread(content);

        // The browser's own scroll anchoring would move the view a second time for what this list already corrects.
        var element = scroller = Div(
            Splat(
                Attributes,
                null,
                ScrollsWithPage ? "overflow-anchor:none;position:relative"
                : Horizontal ? "overflow-x:auto;overflow-anchor:none;position:relative;display:flex;flex-direction:row"
                : "overflow-y:auto;overflow-anchor:none;position:relative"),
            Attr("data-virtual-list", string.Empty),
            table ? Spread() : Attr("role", "feed"),
            Attr("aria-busy", () => Paged?.Busy == true || NearEnd?.Busy == true ? "true" : "false"),
            Label is { } label ? Attr("aria-label", label) : Spread(),
            ScrollsWithPage ? Spread() : On("scroll", OnScroll, ListenerFlags.Passive | ListenerFlags.ScrollPosition),

            // The user's hand on the list (wheel, touch, keys, the scrollbar): an alignment held since a jump ends, and a
            // view held at an edge may leave it. With the page as the scroller, the hand can be anywhere on it.
            ScrollsWithPage ? Spread() : Spread(
                On("wheel", UserScrolls, ListenerFlags.Passive),
                On("touchstart", UserScrolls, ListenerFlags.Passive),
                On("keydown", UserScrolls, ListenerFlags.Passive),
                On("pointerdown", UserScrolls, ListenerFlags.Passive)),

            // Which row has focus: each row says so on focusin (it hears the event first); focus anywhere else in the
            // list, or out of it, lets a row kept for its focus go.
            On("focusin", ListFocusIn),
            FeedKeys && !table && !PlainRows
                ? (feedKeys = new()).Listener(
                    () => focusedKey is { } focused ? IndexOfKey(focused) : -1,
                    () => Count,
                    KeyAt,
                    index => ScrollToIndex(index),
                    BeforeFeed,
                    AfterFeed)
                : Spread(),
            On("focusout", e =>
            {
                if (!e.RelatedInside && focusedKey is not null)
                {
                    focusedKey = null;
                    Update();
                }
            }),
            Header is { } before ? HeaderElement(before) : Spread(),
            body,
            Footer is { } after ? FooterElement(after) : Spread(),
            When(IsEmpty, () => Div(Attr("data-empty", string.Empty), EmptyContent is { } empty ? empty : Spread())),
            NearEnd is { } nearEnd ? When(() => nearEnd.Failed, nearEnd.ErrorRow) : Spread());

        _ = new Effect(() =>
        {
            _ = scrollVersion.Value;
            Scheduler.Untracked(SendScrollWrites);
        });

        if (ScrollsWithPage)
        {
            OnWindow("scroll", OnScroll, ListenerFlags.Passive | ListenerFlags.ScrollPosition);
            OnWindow("resize", OnScroll, ListenerFlags.Passive | ListenerFlags.ScrollPosition);
            OnWindow("wheel", _ => UserScrolls(), ListenerFlags.Passive);
            OnWindow("touchstart", _ => UserScrolls(), ListenerFlags.Passive);
            OnWindow("keydown", _ => UserScrolls(), ListenerFlags.Passive);
            OnWindow("pointerdown", _ => UserScrolls(), ListenerFlags.Passive);

            // The list's own size is its content's: only its place on the page matters here, and only until the page's
            // first scroll event. After that each scroll reads it: the page's position known here is the last scroll
            // event's, and a page that got shorter at its bottom has been scrolled back by the browser since, so the
            // list's place worked out from it would be off by as much, and the window would flip between two places.
            OnResize(element, rect =>
            {
                if (pageScrolled)
                {
                    return;
                }

                var next = pageTop + rect.Y + headerHeight;
                if (Math.Abs(next - origin) > 0.5)
                {
                    scrollTop -= next - origin;
                    origin = next;
                    Update();
                }
            });
        }
        else
        {
            OnResize(element, rect =>
            {
                if (Horizontal)
                {
                    ReadDirection(rect);
                }

                var size = Horizontal ? rect.Width : rect.Height;
                if (size > 0 && size != viewport)
                {
                    viewport = size;
                    Update();
                }
            });
        }

        // Not on the server: a server render shows no paged items, and the browser loads them once mounted.
        OnMount(() =>
        {
            Paged?.Mount();
            if (Horizontal)
            {
                // Before the first jump: it scrolls the other way in a right-to-left list.
                ReadDirection(element.GetRect());
            }

            ScrollToInitial();
        });

        OnCleanup(() =>
        {
            disposed = true;
            scrollTimer?.Dispose();
            NearEnd?.Dispose();
            Paged?.Dispose();
        });

        return element;
    }

    private double Viewport => viewport > 0 ? viewport : InitialViewport;

    private bool Horizontal => Orientation == VirtualOrientation.Horizontal;

    // A sideways list on a right-to-left page (direction: rtl) runs from the right: its start is at the right edge, and
    // its scrollLeft is 0 there and negative toward the end.
    private bool rightToLeft;

    private Element? topSpacer;

    // The feed's keys, when it has them (not a table's rows or a grid's lines).
    private FeedKeys? feedKeys;

    // The top spacer is the row's first item, at its start: the list's left edge, or its right edge in a right-to-left
    // list. Read while the list isn't scrolled away from that edge (mounting, a resize); a scroll position says it too.
    private void ReadDirection(Rect list)
    {
        if (topSpacer is not { } spacer || list.Width <= 0)
        {
            return;
        }

        var at = spacer.GetRect();
        rightToLeft = list.X + list.Width - (at.X + at.Width) < at.X - list.X;
    }

    // Gap is a margin before every item but the first, counted in the item's size.
    private double GapBefore(int index) => index > 0 ? Gap : 0;

    // The top of the list's content: its header, when it has one.
    private double StartTop => -headerHeight;

    // The end of the list's content: its footer, when it has one, at the bottom of the view.
    private double MaxScrollTop => Math.Max(0, sizes.Total + footerHeight - Viewport);

    // How far up the view can be: the list's header, or with ScrollsWithPage the top of the page (content above the
    // list may be in view, and a change to the list mustn't scroll it away).
    private double MinScrollTop => ScrollsWithPage ? -origin : StartTop;

    private bool PinStart => (AnchorMode & VirtualAnchorMode.Start) != 0 && atStart;

    private bool PinEnd => (AnchorMode & VirtualAnchorMode.End) != 0 && atEnd;

    private bool IsEmpty()
    {
        _ = version.Value;
        return Count == 0 && (Paged is null || Paged.Settled);
    }

    private void ScrollToInitial()
    {
        if (restorePending && InitialState is { TopKey: { } topKey } state)
        {
            var index = IndexOfKey(topKey);
            if (index >= 0)
            {
                restorePending = false;
                initialPending = false;
                var top = Math.Max(MinScrollTop, sizes.OffsetOf(index) + state.TopOffset);
                WriteScroll(relative: false, top);
                scrollTop = top;
                TrackEdges();
                Update();
                return;
            }

            // Paged items may not have loaded yet; a list in memory has the item or never will.
            if (Paged is not null)
            {
                return;
            }

            restorePending = false;
        }

        if (initialPending && InitialItemIndex < Count)
        {
            initialPending = false;
            ScrollToIndex(Math.Max(0, InitialItemIndex));
        }
    }

    private void OnScroll(DomEvent e)
    {
        if (e.Scroll is not { } at)
        {
            return;
        }

        if (ScrollsWithPage)
        {
            // The page's position says nothing of where the list is on it: read that, once per scroll.
            pageTop = at.Top;
            pageScrolled = true;
            if (scroller is { } list)
            {
                origin = at.Top + list.GetRect().Y + headerHeight;
            }
        }

        if (Horizontal && Math.Abs(at.Left) > 0.5)
        {
            // scrollLeft is negative from the start of a right-to-left list, and positive in a left-to-right one.
            rightToLeft = at.Left < 0;
        }

        var position = Horizontal ? (rightToLeft ? -at.Left : at.Left) : at.Top;
        var client = Horizontal ? at.ClientWidth : at.ClientHeight;
        var scrollSize = Horizontal ? at.ScrollWidth : at.ScrollHeight;
        scrollTop = position - origin;
        if (client > 0)
        {
            viewport = client;
        }

        // Rows render at their real sizes before they are measured, so the document can be shorter or taller than the
        // sizes known here, and a scroll this list asked for can stop short at the document's end without an event.
        // So the position alone can't tell the user's scroll from the content's: a view held at an edge leaves it only
        // after the user's own input, and is held again once the user brings it back.
        var atDocumentEnd = scrollSize > 0 && position + client >= scrollSize - EdgeSlack;
        var nowAtEnd = atDocumentEnd || scrollTop + Viewport >= sizes.Total + footerHeight - EdgeSlack;
        var nowAtStart = scrollTop <= StartTop + EdgeSlack;
        atEnd = nowAtEnd || (PinEnd && !userInput);
        atStart = nowAtStart || (PinStart && !userInput);
        if ((nowAtEnd && (AnchorMode & VirtualAnchorMode.End) != 0) || (nowAtStart && (AnchorMode & VirtualAnchorMode.Start) != 0))
        {
            userInput = false;
        }

        TrackScrolling();
        Update();
    }

    private void TrackScrolling()
    {
        scrollEvents++;
        if (!scrolling.Peek())
        {
            scrolling.Value = true;
        }

        if (scrollTimer is null)
        {
            sampleTop = scrollTop;
            scrollEvents = 0;
            scrollTimer = After(SampleMs, ScrollSample);
        }
        else if (ScrollSeekPlaceholder is not null && !seeking && Math.Abs(scrollTop - sampleTop) > SeekDistance)
        {
            // Already past the speed within this sample (a scrollbar drag far down): no need to wait for it to end.
            seeking = true;
        }
    }

    private int SampleMs => Math.Max(16, ScrollIdleMs);

    // How far the view moves in one sample at ScrollSeekVelocity.
    private double SeekDistance => ScrollSeekVelocity * SampleMs / 1000;

    private void ScrollSample()
    {
        scrollTimer = null;
        if (disposed)
        {
            return;
        }

        var was = seeking;
        if (scrollEvents == 0)
        {
            scrolling.Value = false;
            seeking = false;
        }
        else
        {
            if (ScrollSeekPlaceholder is not null)
            {
                var moved = Math.Abs(scrollTop - sampleTop);
                seeking = seeking ? moved > SeekDistance / 4 : moved > SeekDistance;
            }

            sampleTop = scrollTop;
            scrollEvents = 0;
            scrollTimer = After(SampleMs, ScrollSample);
        }

        if (seeking != was)
        {
            Update();
        }
    }

    private void ListFocusIn()
    {
        if (rowTookFocus)
        {
            rowTookFocus = false;
        }
        else if (focusedKey is not null)
        {
            focusedKey = null;
            Update();
        }
    }

    private void UserScrolls()
    {
        aligning = null;
        heldKey = null;
        userInput = true;
    }

    private void TrackEdges()
    {
        atStart = scrollTop <= StartTop + EdgeSlack;
        atEnd = scrollTop + Viewport >= sizes.Total + footerHeight - EdgeSlack;
    }

    private object KeyAt(int index)
    {
        if (Paged is not { } paged)
        {
            return keys[index];
        }

        if (!HasKey)
        {
            return index;
        }

        return paged.KeyAt(index) ?? new PlaceholderKey(index);
    }

    private int IndexOfKey(object key)
    {
        if (Paged is not null)
        {
            if (!HasKey)
            {
                return key is int i && i < Count ? i : -1;
            }

            if (key is PlaceholderKey placeholder)
            {
                return placeholder.Index < Count ? placeholder.Index : -1;
            }
        }

        return indexOf.TryGetValue(key, out var index) ? index : -1;
    }

    private double SizeFor(int index)
    {
        var key = KeyAt(index);
        if (measured.TryGetValue(key, out var size) && size.Fits(rowWidth))
        {
            return size.Size + GapBefore(index);
        }

        return (Paged is { } paged ? paged.EstimateAt(index, DefaultSize) : list.EstimateAt(index, DefaultSize)) + GapBefore(index);
    }

    /// <summary>
    /// The items in view, each with how far the view starts below its top: whichever of them is still there after a
    /// change says where the view goes. A short list (the rows on screen), so finding one is cheap.
    /// </summary>
    private Anchor? CaptureAnchor()
    {
        if (sizes.Count == 0)
        {
            return null;
        }

        var first = sizes.IndexAt(scrollTop);
        var last = sizes.IndexAt(scrollTop + Viewport);
        var candidates = new (object Key, double Shift)[last - first + 1];
        for (var i = first; i <= last; i++)
        {
            candidates[i - first] = (KeyAt(i), scrollTop - sizes.OffsetOf(i));
        }

        return new Anchor(candidates);
    }

    /// <summary>Scrolls so the first item of <paramref name="anchor"/> that is still in the list is where it was.</summary>
    private bool RestoreAnchor(Anchor anchor)
    {
        foreach (var (key, shift) in anchor.Candidates)
        {
            var index = IndexOfKey(key);
            if (index >= 0 && !(key is PlaceholderKey))
            {
                heldKey = key;
                var top = Math.Max(MinScrollTop, sizes.OffsetOf(index) + shift);
                if (Math.Abs(top - scrollTop) > 0.01)
                {
                    ScrollBy(top - scrollTop);
                }

                return true;
            }
        }

        return false;
    }

    private void SetList(ItemSource next)
    {
        // What stays still from now on is the anchor mode's to say, not an earlier jump.
        aligning = null;
        heldKey = null;
        var anchor = PinStart || PinEnd ? null : CaptureAnchor();

        list = next;
        var n = next.Count;
        if (keys.Length < n)
        {
            keys = new object[Math.Max(n, keys.Length * 2)];
        }

        indexOf.Clear();
        Groups?.Clear();
        for (var i = 0; i < n; i++)
        {
            var key = next.KeyAt(i);
            keys[i] = key;
            indexOf[key] = i;
            if (Groups is { } groups && next.IsHeaderAt(i))
            {
                groups.Set(i, true);
            }
        }

        Array.Clear(keys, n, keys.Length - n);
        PruneMeasured(n);
        sizes.Reset(n, SizeFor);

        if (PinStart && scrollTop > StartTop)
        {
            WriteScroll(relative: false, StartTop);
            scrollTop = StartTop;
        }
        else if (anchor is not null && !RestoreAnchor(anchor))
        {
            // Every item in view went: stay at the same offset, within the new list.
            ClampScroll();
        }

        version.Value++;
        Update();
    }

    // Sizes of items that left stay in case they come back, but not without bound.
    private void PruneMeasured(int count)
    {
        if (measured.Count <= 2 * count + 64)
        {
            return;
        }

        var kept = new List<KeyValuePair<object, Measure>>();
        foreach (var entry in measured)
        {
            if (IndexOfKey(entry.Key) >= 0)
            {
                kept.Add(entry);
            }
        }

        measured.Clear();
        foreach (var entry in kept)
        {
            measured[entry.Key] = entry.Value;
        }
    }

    private void ClampScroll()
    {
        var max = MaxScrollTop;
        if (scrollTop > max)
        {
            WriteScroll(relative: false, max);
            scrollTop = max;
        }
    }

    private void ScrollBy(double delta)
    {
        WriteScroll(relative: true, delta);
        scrollTop += delta;
    }

    /// <summary>
    /// Sets an item's size, keeping what is on screen still: when the item is above the one at the top of the view,
    /// everything below it moves by the change, and the view scrolls with it. The item at the top of the view keeps its
    /// top where it is, so a row that grows in view grows downwards, unless this is its first measurement: then its top
    /// was only an estimate, and its part on screen is what stays.
    /// </summary>
    private void Resize(int index, double size, bool first)
    {
        var old = sizes.SizeAt(index);
        if (Math.Abs(size - old) < 0.01)
        {
            return;
        }

        var compensate = false;
        if (!PinStart && !PinEnd && sizes.Count > 0)
        {
            var anchor = heldKey is { } held && IndexOfKey(held) is var h && h >= 0 ? h : sizes.IndexAt(scrollTop);
            compensate = index < anchor || (index == anchor && first && sizes.OffsetOf(index) < scrollTop);
        }

        sizes.Set(index, size);
        if (compensate)
        {
            ScrollBy(size - old);
        }
    }

    private void Measured(object key, Rect rect)
    {
        var index = IndexOfKey(key);

        // A focused row kept out of the window is out of the flow, so its box says nothing about its size there.
        if (index < 0 || !window.Peek().Contains(index))
        {
            return;
        }

        // Rows are as wide as the list: another width (the container was resized) reflows them all, so sizes measured
        // at the old width are only estimates now. Rows in view report their new sizes in this same round.
        var size = Horizontal ? rect.Width : rect.Height;
        var across = Horizontal ? rect.Height : rect.Width;
        if (rowWidth >= 0 && Math.Abs(across - rowWidth) > 0.5)
        {
            rowWidth = across;
            Remeasure();
        }
        else if (rowWidth < 0)
        {
            rowWidth = across;
        }

        // Only a row never measured had an estimated top; a row reflowed at a new width had a measured one, and keeps it.
        var first = !measured.ContainsKey(key);
        measured[key] = new Measure(size, across);
        Resize(index, size + GapBefore(index), first);
        QueueUpdate();
    }

    // Rows report their sizes one by one as they settle: the window is worked out again once, after all of them.
    private void QueueUpdate()
    {
        if (updateQueued)
        {
            return;
        }

        updateQueued = true;
        Scheduler.AfterFlush(runQueuedUpdate ??= () =>
        {
            updateQueued = false;
            if (!disposed)
            {
                Realign();
                Update();
            }
        });
    }

    /// <summary>Rebuilds the sizes from the measurements that still fit, keeping what is on screen where it is. O(n).</summary>
    private void Remeasure()
    {
        var anchor = PinStart || PinEnd ? null : CaptureAnchor();
        sizes.Reset(sizes.Count, SizeFor);
        if (anchor is not null)
        {
            RestoreAnchor(anchor);
        }
    }

    /// <summary>Works out the window for the scroll position and sizes known now, and renders it.</summary>
    private void Update()
    {
        if (PinEnd && sizes.Count > 0)
        {
            var end = MaxScrollTop;
            if (Math.Abs(end - scrollTop) > 0.01)
            {
                WriteScroll(relative: false, end);
                scrollTop = end;
            }
        }

        var w = Widen(VirtualWindow.Compute(sizes, scrollTop, Viewport, Overscan));
        window.Value = w;
        topSpace.Value = w.IsEmpty ? 0 : sizes.OffsetOf(w.First);
        bottomSpace.Value = w.IsEmpty ? sizes.Total : sizes.Total - sizes.OffsetOf(w.Last + 1);

        var kept = focusedKey is { } focused && IndexOfKey(focused) is var f && f >= 0 && !w.Contains(f) ? f : -1;
        // Placeholders only while there is one to show: the slot may be taken away mid-fling.
        var seek = seeking && ScrollSeekPlaceholder is not null;
        var stamp = (w, kept, version.Peek(), seek);
        if (stamp != shown)
        {
            shown = stamp;
            var next = new List<Entry>(w.Count + 1);
            for (var i = w.First; i <= w.Last; i++)
            {
                next.Add(EntryAt(i, seek));
            }

            if (kept >= 0)
            {
                next.Add(EntryAt(kept, seek: false));
            }

            rows.Value = next;
        }

        Groups?.Update(w);

        Paged?.RequestAround(w);
        NearEnd?.Check();
        Report(w);
        if (scrollWrites.Count > 0)
        {
            scrollVersion.Value++;
        }
    }

    private void WriteScroll(bool relative, double y) => scrollWrites.Add((relative, y));

    private void SendScrollWrites()
    {
        foreach (var (relative, y) in scrollWrites)
        {
            if (ScrollsWithPage)
            {
                if (relative)
                {
                    ScrollWindowBy(0, y);
                }
                else
                {
                    ScrollWindowTo(0, y + origin);
                }
            }
            else if (Horizontal)
            {
                // Positions here count from the list's start; scrollLeft counts the other way in a right-to-left list.
                var sign = rightToLeft ? -1 : 1;
                if (relative)
                {
                    scroller?.ScrollBy(sign * y, 0);
                }
                else
                {
                    scroller?.ScrollTo(sign * (y + origin), 0);
                }
            }
            else if (relative)
            {
                scroller?.ScrollBy(0, y);
            }
            else
            {
                scroller?.ScrollTo(0, y + origin);
            }
        }

        scrollWrites.Clear();
    }

    private void Report(ItemRange w)
    {
        if (w != reported)
        {
            reported = w;
            OnRangeChanged?.Invoke(w);
        }

        if ((atStart, atEnd) != reportedEdges)
        {
            reportedEdges = (atStart, atEnd);
            OnEdgesChanged?.Invoke(atStart, atEnd);
        }
    }

    /// <summary>The pixel window widened by <see cref="OverscanCount"/> items, then held to <see cref="MaxItemCount"/>.</summary>
    private ItemRange Widen(ItemRange w)
    {
        if (w.IsEmpty)
        {
            return w;
        }

        var first = Math.Max(0, w.First - Math.Max(0, OverscanCount));
        var last = Math.Min(sizes.Count - 1, w.Last + Math.Max(0, OverscanCount));
        if (MaxItemCount > 0 && last - first + 1 > MaxItemCount)
        {
            // Keep the rows from the top of the view down, and as many above it as fit.
            var top = sizes.IndexAt(scrollTop);
            first = Math.Max(first, Math.Min(top, last - MaxItemCount + 1));
            last = first + MaxItemCount - 1;
        }

        return new ItemRange(first, last);
    }

    /// <summary>
    /// The header, measured: it sits above the first row, so its height moves where the rows start. When it changes
    /// size above the view, the view moves with it, as for any content above the view.
    /// </summary>
    private Node HeaderElement(Slot content)
    {
        var element = Div(Attr("data-header", string.Empty), content);
        OnResize(element, rect =>
        {
            var size = Horizontal ? rect.Width : rect.Height;
            var delta = size - headerHeight;
            if (Math.Abs(delta) < 0.01)
            {
                return;
            }

            // Only a view inside the rows is below the header: at 0 the header is what's on screen.
            var above = scrollTop > EdgeSlack;
            headerHeight = size;
            origin += delta;
            if (above && !PinStart)
            {
                // The view was below the header: content moved down by delta, and so does the view.
                WriteScroll(relative: true, delta);
            }
            else
            {
                scrollTop -= delta;
            }

            Update();
        });
        return element;
    }

    /// <summary>The footer, measured: a view held at the end shows it, so the end is below it.</summary>
    private Node FooterElement(Slot content)
    {
        var element = Div(Attr("data-footer", string.Empty), content);
        OnResize(element, rect =>
        {
            var size = Horizontal ? rect.Width : rect.Height;
            if (Math.Abs(size - footerHeight) >= 0.01)
            {
                footerHeight = size;
                Update();
            }
        });
        return element;
    }

    private Entry EntryAt(int index, bool seek)
    {
        if (Paged is not { } paged)
        {
            return new Entry(keys[index], list.ItemAt(index), true, seek);
        }

        return paged.TryItem(index, out var item)
            ? new Entry(KeyAt(index), item, true, seek)
            : new Entry(KeyAt(index), null, false, seek);
    }

    private Node RenderRow(Entry entry)
    {
        var key = entry.Key;
        var table = Layout == VirtualLayout.Table;
        var at = IndexOfKey(key);
        var real = entry.Loaded && !entry.Seek;

        // A placeholder holds the place of the row it stands for, at the size known for it, and isn't measured.
        var fixedSize = real ? -1 : Math.Max(0, sizes.SizeAt(at) - GapBefore(at));
        var header = real && Groups is { } groups && groups.Contains(at);
        Content content = entry.Seek
            ? ScrollSeekPlaceholder!.With(at)
            : entry.Loaded
            ? Row is { } row ? row(entry.Item) : Text(entry.Item?.ToString() ?? string.Empty)
            : Placeholder is { } placeholder ? placeholder.With(at) : Spread();

        var element = El(
            ItemElement ?? (table ? "tr" : "article"),
            table
                ? Attr("aria-rowindex", () => Format(IndexAt(key) + (TableHeader is null ? 1 : 2)))
                : PlainRows ? Attr("role", "presentation")
                : Spread(
                    Attr("tabindex", "0"),
                    Attr("aria-posinset", () => Format(IndexAt(key) + 1)),
                    Attr("aria-setsize", SetSize)),
            Attr("data-index", () => Format(IndexAt(key))),
            Style(() => RowStyle(key, fixedSize, header)),
            On("focusin", () =>
            {
                focusedKey = key;
                rowTookFocus = true;
            }),
            content);

        if (real)
        {
            OnResize(element, rect => Measured(key, rect));
        }

        feedKeys?.Rendered(key, element);
        return element;
    }

    // Null for a plain row in flow, so rows carry no style attribute unless they need one.
    private string? RowStyle(object key, double fixedSize, bool header)
    {
        var index = IndexAt(key);
        var kept = index >= 0 && !window.Value.Contains(index);
        string? style = kept ? KeptStyle : null;
        if (fixedSize >= 0)
        {
            style = Join(style, SizeStyle(fixedSize));
        }

        if (Horizontal)
        {
            style = Join(style, "flex:none");
        }

        if (!kept && Gap > 0 && index > 0)
        {
            style = Join(style, (Horizontal ? "margin-inline-start:" : "margin-top:") + Px(Gap));
        }

        if (!kept && header)
        {
            style = Join(style, (Horizontal ? "position:sticky;z-index:1;inset-inline-start:" : "position:sticky;z-index:1;top:") + Px(StickyOffset));
        }

        return style;
    }

    private static string Join(string? style, string part) => style is null ? part : style + ";" + part;

    private int IndexAt(object key)
    {
        _ = version.Value;
        return IndexOfKey(key);
    }

    private string SetSize()
    {
        _ = version.Value;

        // An infinite feed doesn't know its size: -1, as ARIA says for an unknown size.
        var more = HasMore?.Invoke() ?? OnNearEnd is not null;
        return more ? "-1" : Format(Count);
    }

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Px(double px) => px.ToString("0.###", CultureInfo.InvariantCulture) + "px";

    private string SizeStyle(double px) => (Horizontal ? "width:" : "height:") + Px(px);

    private string SpacerStyle(double px) => Horizontal ? SizeStyle(px) + ";flex:none" : SizeStyle(px);

    /// <summary>
    /// Paged items (ItemsProvider): the items loaded so far by index, the loader of each page, the total (-1 until
    /// known), and after Refresh with a Key the item that was at the top of the view, found again when its page loads.
    /// Made only by <c>VirtualList{T}.ItemsProvider</c>'s setter.
    /// </summary>
    internal sealed class PagedItems : PageFeature
    {
        private readonly VirtualListCore list;
        private readonly Func<int, int, CancellationToken, Task<ItemSource.Page>> provider;
        private readonly Signal<int> pagesLoading = new(0);

        // Each loaded item as its page and its place in it: read through the page, so a struct item is boxed only to render.
        private readonly Dictionary<int, (ItemSource Page, int At)> loaded = new();
        private readonly Dictionary<int, BoundedLoader> pages = new();
        private int total = -1;
        private Anchor? pendingAnchor;
        private int pendingAnchorPages;

        public PagedItems(VirtualListCore list, Func<int, int, CancellationToken, Task<ItemSource.Page>> provider)
        {
            this.list = list;
            this.provider = provider;
        }

        public override int Total => total;

        public override bool Busy => pagesLoading.Value > 0;

        public override bool Settled => total >= 0 && pagesLoading.Value == 0;

        public override object? KeyAt(int index) => loaded.TryGetValue(index, out var at) ? at.Page.KeyAt(at.At) : null;

        public override double EstimateAt(int index, double fallback) =>
            loaded.TryGetValue(index, out var at) ? at.Page.EstimateAt(at.At, fallback) : fallback;

        public override bool TryItem(int index, out object? item)
        {
            if (loaded.TryGetValue(index, out var at))
            {
                item = at.Page.ItemAt(at.At);
                return true;
            }

            item = null;
            return false;
        }

        public override void Mount() => RequestPage(0);

        public override void Refresh()
        {
            // With a key, the item at the top of the view is looked for in the new pages, and the view follows it.
            pendingAnchor = list.HasKey ? list.CaptureAnchor() : null;
            pendingAnchorPages = 2;
            Dispose();
            pages.Clear();
            loaded.Clear();
            list.indexOf.Clear();
            list.Groups?.Clear();
            pagesLoading.Value = 0;
            list.version.Value++;
            RequestAround(list.window.Peek());
        }

        public override void RequestAround(ItemRange w)
        {
            if (total <= 0 || w.IsEmpty)
            {
                return;
            }

            var size = Math.Max(1, list.PageSize);
            for (var page = w.First / size; page <= Math.Min(w.Last, total - 1) / size; page++)
            {
                RequestPage(page);
            }
        }

        public override void Dispose()
        {
            foreach (var page in pages.Values)
            {
                page.Dispose();
            }
        }

        private void RequestPage(int page)
        {
            if (HydrationData.IsServerRendering || pages.ContainsKey(page))
            {
                return;
            }

            var size = Math.Max(1, list.PageSize);
            var loader = new BoundedLoader(
                async ct =>
                {
                    var result = await provider(page * size, size, ct);
                    Scheduler.Batch(() => PageLoaded(page * size, result));
                },
                () => pagesLoading.Value--,
                list.MaxAttempts,
                list.RetryDelayMs,
                () => pagesLoading.Value--);
            pages[page] = loader;
            pagesLoading.Value++;
            loader.Start();
        }

        private void PageLoaded(int start, ItemSource.Page page)
        {
            var grown = 0;
            if (page.TotalCount != total)
            {
                // Only when the total changes (the first page, a refresh, a list that grew): O(n), once.
                grown = total < 0 ? 0 : page.TotalCount - total;
                total = Math.Max(0, page.TotalCount);
                list.sizes.Reset(total, list.SizeFor);
            }

            for (var j = 0; j < page.Items.Count && start + j < total; j++)
            {
                var index = start + j;
                loaded[index] = (page.Items, j);
                list.Groups?.Set(index, page.Items.IsHeaderAt(j));

                var key = list.KeyAt(index);
                if (list.HasKey)
                {
                    list.indexOf[key] = index;
                }

                // Its measured size when the key has one (after a refresh, at another index), else its estimate.
                list.Resize(index, list.SizeFor(index), first: false);
            }

            if (pendingAnchor is { } anchor)
            {
                if (list.RestoreAnchor(anchor))
                {
                    pendingAnchor = null;
                }
                else if (--pendingAnchorPages <= 0)
                {
                    // Two pages and not found: it went, or moved far. Stay where the view is.
                    pendingAnchor = null;
                }
                else if (grown != 0 && Math.Max(0, list.sizes.IndexAt(list.scrollTop) + grown) is var guess && guess < total)
                {
                    // Items were added or removed somewhere: before the view is the likely place, so look there next.
                    RequestPage(guess / Math.Max(1, list.PageSize));
                }
            }

            list.version.Value++;
            list.Update();
            list.ScrollToInitial();
        }
    }

    /// <summary>
    /// Loading more near the end (OnNearEnd): the loader, the count a load started from, and the count at which a load
    /// brought nothing. Made only by <c>VirtualList{T}.OnNearEnd</c>'s setter.
    /// </summary>
    internal sealed class NearEndLoads : NearEndFeature
    {
        private readonly VirtualListCore list;
        private BoundedLoader? loader;
        private int from = -1;
        private int exhaustedAt = -1;

        public NearEndLoads(VirtualListCore list) => this.list = list;

        public override BoundedLoader? Loader => loader;

        public override bool Busy => loader?.State is LoadState.Loading or LoadState.Waiting;

        public override bool Failed => loader?.State == LoadState.Failed;

        public override void Prepare()
        {
            if (list.OnNearEnd is { } onNearEnd)
            {
                loader = new BoundedLoader(onNearEnd, Loaded, list.MaxAttempts, list.RetryDelayMs);
            }
        }

        public override void Check()
        {
            if (loader is null || HydrationData.IsServerRendering || loader.State != LoadState.Idle)
            {
                return;
            }

            // A load that brought nothing isn't repeated until the list changes, so a feed at its end doesn't ask forever.
            if (exhaustedAt == list.Count || (list.HasMore is { } more && !more()))
            {
                return;
            }

            if (list.sizes.Total - (list.scrollTop + list.Viewport) > list.NearEndThreshold)
            {
                return;
            }

            from = list.Count;
            loader.Start();
        }

        public override Node ErrorRow()
        {
            if (list.LoadError is { } slot)
            {
                return Div(Attr("data-load-error", string.Empty), slot.With(loader!));
            }

            return Div(
                Attr("data-load-error", string.Empty),
                Attr("role", "alert"),
                Span("Couldn't load more items. "),
                Button(Type("button"), OnClick(() => loader!.Retry()), "Retry"));
        }

        public override void Dispose() => loader?.Dispose();

        private void Loaded()
        {
            if (list.Count == from)
            {
                exhaustedAt = list.Count;
            }

            // The new items may still leave the end in reach: Update asks again, once per load.
            list.Update();
        }
    }

    /// <summary>
    /// Sticky group headers (IsGroupHeader): the indexes of the header items, and the copy of the one in effect when its
    /// own row is above the window. Made only by <c>VirtualList{T}.IsGroupHeader</c>'s setter.
    /// </summary>
    internal sealed class GroupHeaders : GroupFeature
    {
        private readonly VirtualListCore list;
        private readonly SortedSet<int> headers = new();
        private readonly Signal<IReadOnlyList<Entry>> pinned = new(Array.Empty<Entry>());

        public GroupHeaders(VirtualListCore list) => this.list = list;

        public override void Clear() => headers.Clear();

        public override void Set(int index, bool isHeader)
        {
            if (isHeader)
            {
                headers.Add(index);
            }
            else
            {
                headers.Remove(index);
            }
        }

        public override bool Contains(int index) => headers.Contains(index);

        public override Content Render() => new For<Entry, object>(() => pinned.Value, e => e.Key, RenderPinned);

        // The group header in effect at the top of the view, when its own row is above the window: a copy of it sticks.
        public override void Update(ItemRange w)
        {
            var header = -1;
            if (!w.IsEmpty && headers.Count > 0)
            {
                var top = list.sizes.IndexAt(Math.Max(0, list.scrollTop + list.StickyOffset));
                if (top >= headers.Min)
                {
                    // O(log n): the largest header index at or before the top item.
                    header = headers.GetViewBetween(headers.Min, top).Max;
                }
            }

            var current = pinned.Peek();
            if (header < 0 || header >= w.First)
            {
                if (current.Count > 0)
                {
                    pinned.Value = Array.Empty<Entry>();
                }

                return;
            }

            var entry = list.EntryAt(header, seek: false);
            if (current.Count != 1 || !current[0].Equals(entry))
            {
                pinned.Value = new[] { entry };
            }
        }

        /// <summary>
        /// The copy of a group header whose own row is above the window: it takes no room in the flow (a box of no
        /// height that sticks, with the header overflowing it), and rows after it paint over it, as later sticky headers do.
        /// </summary>
        private Node RenderPinned(Entry entry)
        {
            var holder = list.Horizontal
                ? "position:sticky;z-index:1;width:0;flex:none;overflow:visible;inset-inline-start:" + Px(list.StickyOffset)
                : "position:sticky;z-index:1;height:0;overflow:visible;top:" + Px(list.StickyOffset);
            return Div(
                Attr("data-pinned-header", string.Empty),
                Attr("aria-hidden", "true"),
                Attr("inert", string.Empty),
                Style(holder),
                El(
                    list.ItemElement ?? "article",
                    list.Horizontal ? Style("height:100%") : Spread(),
                    list.Row is { } row ? row(entry.Item) : Text(entry.Item?.ToString() ?? string.Empty)));
        }
    }

    /// <summary>A measured size, and the row width it was measured at: at another width it is only an estimate.</summary>
    private readonly struct Measure
    {
        public Measure(double size, double width)
        {
            Size = size;
            Width = width;
        }

        public double Size { get; }

        public double Width { get; }

        public bool Fits(double width) => width < 0 || Math.Abs(Width - width) <= 0.5;
    }

    /// <summary>The items in view and where the view starts within each.</summary>
    private sealed class Anchor
    {
        public Anchor((object Key, double Shift)[] candidates) => Candidates = candidates;

        public (object Key, double Shift)[] Candidates { get; }
    }

    /// <summary>The key of a row whose item has not loaded yet, with a Key set.</summary>
    private sealed class PlaceholderKey : IEquatable<PlaceholderKey>
    {
        public PlaceholderKey(int index) => Index = index;

        public int Index { get; }

        public bool Equals(PlaceholderKey? other) => other is not null && other.Index == Index;

        public override bool Equals(object? obj) => Equals(obj as PlaceholderKey);

        public override int GetHashCode() => Index;
    }

    /// <summary>A row of the window: its key and item, or a placeholder for an item not loaded yet.</summary>
    private readonly struct Entry : IEquatable<Entry>
    {
        public Entry(object key, object? item, bool loaded, bool seek)
        {
            Key = key;
            Item = item;
            Loaded = loaded;
            Seek = seek;
        }

        public object Key { get; }

        public object? Item { get; }

        public bool Loaded { get; }

        // Shown as ScrollSeekPlaceholder while the list is scrolled fast.
        public bool Seek { get; }

        // A key whose item changes (another object, or loaded at last) is a new row, as For does for any list; so is a
        // row that turns into a scroll-seek placeholder or back.
        public bool Equals(Entry other) =>
            Loaded == other.Loaded && Seek == other.Seek && Equals(Key, other.Key)
            && (!Loaded || Equals(Item, other.Item));

        public override bool Equals(object? obj) => obj is Entry other && Equals(other);

        public override int GetHashCode() => Key.GetHashCode();
    }
}

/// <summary>
/// An optional part of <see cref="VirtualListCore"/>, called only through these methods: the core holds one only when
/// the app turned the part on, and an override of a type never made isn't compiled into the app.
/// </summary>
internal abstract class GroupFeature
{
    public abstract void Clear();

    public abstract void Set(int index, bool isHeader);

    public abstract bool Contains(int index);

    public abstract Content Render();

    public abstract void Update(ItemRange window);
}

/// <summary>Paged items, an optional part of <see cref="VirtualListCore"/> (see <see cref="GroupFeature"/>).</summary>
internal abstract class PageFeature
{
    public abstract int Total { get; }

    public abstract bool Busy { get; }

    public abstract bool Settled { get; }

    // The key of a loaded item, or null while its page loads.
    public abstract object? KeyAt(int index);

    public abstract double EstimateAt(int index, double fallback);

    public abstract bool TryItem(int index, out object? item);

    public abstract void Mount();

    public abstract void Refresh();

    public abstract void RequestAround(ItemRange window);

    public abstract void Dispose();
}

/// <summary>Loading more near the end, an optional part of <see cref="VirtualListCore"/> (see <see cref="GroupFeature"/>).</summary>
internal abstract class NearEndFeature
{
    public abstract BoundedLoader? Loader { get; }

    public abstract bool Busy { get; }

    public abstract bool Failed { get; }

    public abstract void Prepare();

    public abstract void Check();

    public abstract Node ErrorRow();

    public abstract void Dispose();
}

/// <summary>A list of items as objects, for <see cref="VirtualListCore"/>: the one generic piece is the small wrapper.</summary>
internal abstract class ItemSource
{
    public static readonly ItemSource Empty = new ListSource<object?>(Array.Empty<object?>(), null, null, null);

    public abstract int Count { get; }

    // Boxes a struct item: only for rows being rendered.
    public abstract object? ItemAt(int index);

    // The per-item reads a list change makes for every item, typed in ListSource<T>, so they box nothing.
    public abstract object KeyAt(int index);

    public abstract double EstimateAt(int index, double fallback);

    public abstract bool IsHeaderAt(int index);

    /// <summary>One page of an items provider.</summary>
    internal sealed class Page
    {
        public Page(ItemSource items, int totalCount)
        {
            Items = items;
            TotalCount = totalCount;
        }

        public ItemSource Items { get; }

        public int TotalCount { get; }
    }
}

internal sealed class ListSource<T> : ItemSource
{
    private readonly IReadOnlyList<T> items;
    private readonly Func<T, object>? key;
    private readonly Func<T, double>? estimate;
    private readonly Func<T, bool>? isHeader;

    public ListSource(IReadOnlyList<T> items, Func<T, object>? key, Func<T, double>? estimate, Func<T, bool>? isHeader)
    {
        this.items = items;
        this.key = key;
        this.estimate = estimate;
        this.isHeader = isHeader;
    }

    public override int Count => items.Count;

    public override object? ItemAt(int index) => items[index];

    public override object KeyAt(int index) =>
        key is not null ? key(items[index]) : (object?)items[index] ?? throw new InvalidOperationException("A null item needs a Key.");

    public override double EstimateAt(int index, double fallback) => estimate is not null ? estimate(items[index]) : fallback;

    public override bool IsHeaderAt(int index) => isHeader is not null && isHeader(items[index]);
}
