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
/// The logic of <see cref="VirtualList{T}"/>, over items as objects: one copy of it serves every item type (generic code
/// is compiled once per type argument), and <see cref="VirtualList{T}"/> only converts.
/// </summary>
internal sealed class VirtualListCore : Component, INearEndOwner
{
    // A row kept for its focus while it is out of the window: in the document (focus and the accessibility tree keep it)
    // but clipped to nothing at the start of the content, the usual visually-hidden box. It takes no room and adds no
    // scrollable space, in either reading direction, where a box parked far off one side would add it in the other.
    internal const string KeptStyle =
        "position:absolute;top:0;inset-inline-start:0;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);white-space:nowrap";

    // How close to an edge, in pixels, still counts as being at it (scroll positions are fractional).
    private const double EdgeSlack = 2;

    // Two roundings of half a pixel: a scroll event nearer than this to the position asked for is that scroll, rounded.
    private const double MaxRounding = 1;

    private readonly SizeIndex sizes = new();
    private readonly Dictionary<object, int> indexOf = new();
    private readonly Dictionary<object, Measure> measured = new();
    private readonly Signal<ItemRange> window = new(ItemRange.Empty);
    private readonly Signal<Length> topSpace = new(new Length(0));
    private readonly Signal<Length> bottomSpace = new(new Length(0));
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

    // With the page as the scroller: the list's own top border and padding, between its edge and its first content.
    private double? topInset;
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

    // For a grid, the item being read in the held row: its line's other items may move to another line than it does.
    private object? heldItem;

    // Scroll writes wait for the spacers and rows they depend on: sent before them, a scroll past the old end would be
    // cut short by the browser. Update bumps the version after setting those, so the effect that sends these runs after
    // theirs in the same flush.

    // One scroll for all of an update's.
    private bool scrollPending;
    private bool scrollRelative;
    private double scrollBy;

    // The position last asked for, in the scroller's coordinates, or the browser's own when the user moved it. A browser
    // rounds every scroll to whole device pixels, and rows report their sizes one at a time, each with its own
    // correction: worked out from here, the roundings of a screenful of rows don't add up to a visible move.
    private double asked;
    private bool scrollSent;

    // The browser's position may be ahead of the one known here, so only a scroll relative to it is right.
    private bool userScrolling;

    // The part of a relative scroll still to be made: those go out in whole pixels.
    private double carry;
    private double tableHeaderHeight;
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
    private bool restQueued;
    private bool disposed;
    private Action? runQueuedUpdate;

    // Set by a row's focusin, read by the list's own focusin for the same event (which reaches the row first): focus
    // that lands in the list outside any row lets the kept row go.
    private bool rowTookFocus;

    private bool restorePending;

    // Paged items with a Key: the view was sent to where the saved item used to be, and its page is loading.
    private bool restoreGuessed;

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

    // For VirtualGrid, whose items move to other rows: which of these item keys is the first one still there, and the
    // row it is in now (-1 for none).
    internal Func<(object Key, double Shift)[], (int Which, int Row)>? Locate { get; set; }

    // For VirtualGrid: the row that holds focus, when its item moved to another one.
    internal void MoveFocusTo(object? rowKey) => focusedKey = rowKey;

    // Puts the view back where it is meant to be, after focusing an element scrolled it.
    internal void KeepScroll()
    {
        // Where a page is scrolled to isn't known before its first scroll event, so there is nowhere to put it back to.
        if (ScrollsWithPage && !pageScrolled && !scrollSent)
        {
            return;
        }

        WriteScroll(relative: false, scrollTop);
        scrollVersion.Value++;
    }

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

        return new VirtualListState(topKey, topOffset, topKey is null ? -1 : IndexOfKey(topKey), sizesNow);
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

        // The page may read the other way since the last jump: an app that changes its language while it is open.
        ReadDirection();
        aligning = (KeyAt(index), align);
        heldKey = null;
        realigns = 0;

        // The app moves the view now: what the user's hand did before doesn't take it from an edge it is held at.
        userInput = false;
        AlignTo(index, align);
        Update();
    }

    // For the feed's keys: an item that is in view stays where it is, and one that isn't, or not all of it, goes to the
    // start. Either way later layouts keep it there, until the user's next input.
    internal void Reveal(int index)
    {
        var top = TopOf(index);
        if (top >= scrollTop + ScrollPaddingStart && sizes.OffsetOf(index) + sizes.SizeAt(index) <= scrollTop + Viewport - ScrollPaddingEnd)
        {
            aligning = null;
            heldKey = KeyAt(index);
            heldItem = null;
            return;
        }

        ScrollToIndex(index);
    }

    private bool AlignTo(int index, ScrollAlign align)
    {
        // The first item at the start: the very top, so a header shows too. The last one at the end: the very end, so a
        // footer shows too, unless that would push the item itself out of view.
        // Scroll padding narrows the view the item is aligned in, and moves it down by the padding at the start.
        // A table's header row, above its rows, takes its height from the view in the same way.
        var clear = Math.Max(1, Viewport - tableHeaderHeight - ScrollPaddingStart - ScrollPaddingEnd);
        var top = index == 0 && align == ScrollAlign.Start
            ? StartInView
            : index == Count - 1 && align == ScrollAlign.End && footerHeight < clear
            ? Math.Max(StartTop, MaxScrollTop)
            : Math.Max(StartInView, Math.Min(VirtualWindow.ScrollTopFor(sizes, index, clear, align) - ScrollPaddingStart, MaxScrollTop));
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
                Scheduler.Untracked(() => SetList(next));
            });
        }

        // Before the rows, which the feed below builds as it is made: each tells the keys it is there.
        if (FeedKeys && !table && !PlainRows)
        {
            feedKeys = new();
        }

        var spacerTag = SpacerElement ?? (table ? "tr" : "div");
        var content = new Content[]
        {
            topSpacer = El(spacerTag, Attr("data-spacer", "top"), Attr("aria-hidden", "true"), Style(() => SpacerStyle(topSpace.Value.Px))),
            Groups is { } groups ? groups.Render() : Spread(),
            new For<Entry, object>(() => rows.Value, e => e.Key, RenderRow),
            bottomSpacer = El(spacerTag, Attr("data-spacer", "bottom"), Attr("aria-hidden", "true"), Style(() => SpacerStyle(bottomSpace.Value.Px))),
        };

        Content body = table
            ? El(
                "table",
                Attr("aria-rowcount", () => { _ = version.Value; return Format(Count + (TableHeader is null ? 0 : 1)); }),
                TableHeader is { } header ? TableHeaderElement(header) : Spread(),
                El("tbody", content))
            : Div(

                // Only articles belong in a feed, so the header, the footer and the error row stay outside it. The
                // element makes no box: the rows are laid out, and stick, as children of the scroller.
                Attr("role", "feed"),
                Attr("aria-busy", Busy),
                Label is { } name ? Attr("aria-label", name) : Spread(),
                Style("display:contents"),
                Spread(content));

        // The browser's own scroll anchoring would move the view a second time for what this list already corrects.
        var element = scroller = Div(
            Splat(
                Attributes,
                null,
                ScrollsWithPage ? "overflow-anchor:none;position:relative"
                : Horizontal ? "overflow-x:auto;overflow-anchor:none;position:relative;display:flex;flex-direction:row"
                : "overflow-y:auto;overflow-anchor:none;position:relative"),
            Attr("data-virtual-list", string.Empty),
            table ? TableScroller() : Spread(),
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
            feedKeys is not null
                ? feedKeys.Listener(
                    () => focusedKey is { } focused ? IndexOfKey(focused) : -1,
                    () => Count,
                    KeyAt,
                    Reveal,
                    KeepScroll,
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
            Header is { } before ? headerBox = HeaderElement(before) : Spread(),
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

            // Before the feed's own keys, which hold the article they move to: after them, this would let it go again.
            OnWindow("keydown", _ => UserScrolls(), ListenerFlags.Passive | ListenerFlags.Capture);
            OnWindow("pointerdown", _ => UserScrolls(), ListenerFlags.Passive);

            // The list's own size is its content's: only its place on the page matters here, and only until the page's
            // first scroll event. After that each scroll reads it: the page's position known here is the last scroll
            // event's, and a page that got shorter at its bottom has been scrolled back by the browser since, so the
            // list's place worked out from it would be off by as much, and the window would flip between two places.
            OnResize(element, rect =>
            {
                if (topInset is null && (headerBox ?? topSpacer)!.GetRect() is { Width: > 0 } start)
                {
                    // Only once it is laid out: a hidden list has no places to compare.
                    topInset = Math.Max(0, start.Y - element.GetRect().Y);
                }

                if (pageScrolled)
                {
                    return;
                }

                var next = pageTop + rect.Y + (topInset ?? 0) + headerHeight;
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
                ReadDirection();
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
            ReadDirection();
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

    private string Busy() => Paged?.Busy == true || NearEnd?.Busy == true ? "true" : "false";

    // A table's rows don't take focus, so its scroller does: without that, some browsers give the keyboard no way to
    // scroll it.
    private Content TableScroller() => Spread(
        Attr("aria-busy", Busy),
        Label is { } label ? Spread(Attr("role", "region"), Attr("aria-label", label)) : Spread(),
        ScrollsWithPage ? Spread() : Attr("tabindex", "0"));

    double INearEndOwner.RemainingBelow => sizes.Total - (scrollTop + Viewport);

    void INearEndOwner.AfterLoad() => Update();

    private double Viewport => viewport > 0 ? viewport : InitialViewport;

    private bool Horizontal => Orientation == VirtualOrientation.Horizontal;

    // A sideways list on a right-to-left page (direction: rtl) runs from the right: its start is at the right edge, and
    // its scrollLeft is 0 there and negative toward the end.
    private bool rightToLeft;

    private Element? topSpacer;
    private Element? bottomSpacer;
    private Element? headerBox;

    // The feed's keys, when it has them (not a table's rows or a grid's lines).
    private FeedKeys? feedKeys;

    // The spacers are the row's first and last item, so the one that is further left says which way it runs, wherever the
    // list is scrolled to. At the same place, in a list that is hidden or empty, they say nothing; a scroll position says
    // it too.
    private void ReadDirection()
    {
        if (!Horizontal || topSpacer is not { } first || bottomSpacer is not { } last)
        {
            return;
        }

        var ahead = last.GetRect().X - first.GetRect().X;
        if (ahead != 0)
        {
            rightToLeft = ahead < 0;
        }
    }

    // Gap is a margin before every item but the first, counted in the item's size.
    private double GapBefore(int index) => index > 0 ? Gap : 0;

    private double TopOf(int index) => sizes.OffsetOf(index) + GapBefore(index);

    // The top of the list's content: its header, when it has one.
    private double StartTop => -headerHeight;

    // The end of the list's content: its footer, when it has one, at the bottom of the view.
    private double MaxScrollTop => Math.Max(0, ContentEnd - Viewport);

    private double ContentEnd => tableHeaderHeight + sizes.Total + footerHeight;

    // How far up the view can be: the list's header, or with ScrollsWithPage the top of the page (content above the
    // list may be in view, and a change to the list mustn't scroll it away).
    private double MinScrollTop => ScrollsWithPage ? -origin : StartTop;

    // Where the view goes to show the start: in a page, below what covers the top of the window (ScrollPaddingStart).
    private double StartInView => ScrollsWithPage ? Math.Max(MinScrollTop, StartTop - ScrollPaddingStart) : StartTop;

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
                ShowSaved(index, state.TopOffset);
                return;
            }

            // A list in memory has the item or never will; of paged items only the first page is asked for by itself.
            if (Paged is { } paged)
            {
                if (Count == 0)
                {
                    return;
                }

                var was = Math.Min(state.TopIndex, Count - 1);
                if (!restoreGuessed)
                {
                    // Go to where the item was: that loads the page there, which says whether it still is.
                    restoreGuessed = true;
                    if (was < state.TopIndex)
                    {
                        // The list is shorter now: its end.
                        initialPending = false;
                        ScrollToIndex(was, ScrollAlign.End);
                    }
                    else
                    {
                        ShowSaved(was, state.TopOffset);
                    }
                }

                // With that page loaded and the item not in it, the same place in the list is the closest there is.
                restorePending = restorePending && paged.KeyAt(was) is null;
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

    private void ShowSaved(int index, double offset)
    {
        initialPending = false;
        var top = Math.Max(MinScrollTop, sizes.OffsetOf(index) + offset);
        WriteScroll(relative: false, top);
        scrollTop = top;
        TrackEdges();
        Update();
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
                origin = at.Top + list.GetRect().Y + (topInset ?? 0) + headerHeight;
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
        // Only the first event after a scroll of this list's own can be that scroll, rounded: the user can move by a
        // pixel too.
        if (scrollSent && Math.Abs(asked - position) <= MaxRounding)
        {
            position = asked + carry;
            userScrolling = false;
        }
        else
        {
            asked = position;
            carry = 0;
            userScrolling = true;
        }

        scrollSent = false;
        scrollTop = position - origin;
        if (client > 0)
        {
            viewport = client;
        }

        // Scrolling doesn't always come with an input event (a fling that was still running, find-in-page), so an item
        // that is out of view is let go here: held on, it would move the view for rows the user isn't near. Not at the
        // event of this list's own scroll, which put the item where it was: with only its end in view, and an estimate
        // shorter than the item, it would seem to be out of view until it is measured.
        if (userScrolling && heldKey is { } held && IndexOfKey(held) is var h && h >= 0
            && (sizes.OffsetOf(h) + sizes.SizeAt(h) < scrollTop - EdgeSlack || sizes.OffsetOf(h) > scrollTop + Viewport + EdgeSlack))
        {
            heldKey = null;
        }

        // Rows render at their real sizes before they are measured, so the document can be shorter or taller than the
        // sizes known here, and a scroll this list asked for can stop short at the document's end without an event.
        // So the position alone can't tell the user's scroll from the content's: a view held at an edge leaves it only
        // after the user's own input, and is held again once the user brings it back.
        var atDocumentEnd = scrollSize > 0 && position + client >= scrollSize - EdgeSlack;
        var nowAtEnd = atDocumentEnd || scrollTop + Viewport >= ContentEnd - EdgeSlack;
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
        var was = seeking;
        if (scrollEvents == 0)
        {
            scrolling.Value = false;
            seeking = false;
            userScrolling = false;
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
        userScrolling = true;
        if (restoreGuessed)
        {
            restorePending = false;
        }
    }

    private void TrackEdges()
    {
        atStart = scrollTop <= StartTop + EdgeSlack;
        atEnd = scrollTop + Viewport >= ContentEnd - EdgeSlack;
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

        // An item can be in two loaded pages: the server added one before it between the two loads. The page loaded last
        // is right, so the item is there, and the row left at its old place goes by its index: rows with one key can't
        // both be shown.
        return paged.KeyAt(index) is { } key && indexOf.TryGetValue(key, out var at) && at == index ? key : new PlaceholderKey(index);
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

        // A page can say that the list is shorter now than where a page loaded before put the item.
        return indexOf.TryGetValue(key, out var index) && index < Count ? index : -1;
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
    /// The items in view, each with how far the view starts below its own top, under its gap (the first item has none,
    /// and gets one when items are added before it): whichever of them is still there after a change says where the view
    /// goes. A short list (the rows on screen), so finding one is cheap.
    /// </summary>
    private Anchor? CaptureAnchor()
    {
        if (sizes.Count == 0)
        {
            return null;
        }

        var first = sizes.IndexAt(scrollTop);
        var last = sizes.IndexAt(scrollTop + Viewport);

        // In a grid the item held so far comes first, wherever in its row it is.
        var row = heldItem is not null && heldKey is { } held ? IndexOfKey(held) : -1;
        var extra = row >= 0 ? 1 : 0;
        var candidates = new (object Key, double Shift)[last - first + 1 + extra];
        if (extra > 0)
        {
            candidates[0] = (heldItem!, scrollTop - TopOf(row));
        }

        for (var i = first; i <= last; i++)
        {
            candidates[i - first + extra] = (KeyAt(i), scrollTop - TopOf(i));
        }

        return new Anchor(candidates);
    }

    /// <summary>Scrolls so the first item of <paramref name="anchor"/> that is still in the list is where it was.</summary>
    private bool RestoreAnchor(Anchor anchor)
    {
        if (Locate is { } locate)
        {
            var (which, row) = locate(anchor.Candidates);
            if (which < 0)
            {
                return false;
            }

            heldItem = anchor.Candidates[which].Key;
            Hold(row, anchor.Candidates[which].Shift);
            return true;
        }

        foreach (var (key, shift) in anchor.Candidates)
        {
            var index = IndexOfKey(key);
            if (index >= 0 && !(key is PlaceholderKey))
            {
                Hold(index, shift);
                return true;
            }
        }

        return false;
    }

    private void Hold(int index, double shift)
    {
        heldKey = KeyAt(index);
        var top = Math.Max(MinScrollTop, TopOf(index) + shift);
        if (Math.Abs(top - scrollTop) > 0.01)
        {
            ScrollBy(top - scrollTop);
        }
    }

    private void SetList(ItemSource next)
    {
        // What stays still from now on is the anchor mode's to say, not an earlier jump.
        aligning = null;
        var anchor = PinStart || PinEnd ? null : CaptureAnchor();
        heldKey = null;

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
            WriteScroll(relative: false, StartInView);
            scrollTop = StartInView;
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
    /// was only an estimate, and its part on screen is what stays. An item held since a change has its top where it was
    /// on screen, so it keeps that, measured or not (a grid's items are in new lines after a change).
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
            var held = heldKey is { } key ? IndexOfKey(key) : -1;
            var anchor = held >= 0 ? held : sizes.IndexAt(scrollTop);
            compensate = index < anchor || (index == anchor && held < 0 && first && sizes.OffsetOf(index) < scrollTop);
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
                Update(settling: true);
            }
        });
    }

    // The window after rows were measured. A browser measures rows between layout and paint, but not those added by
    // that: they would be painted once with the view placed by their estimates. So only what is in view is added now, and
    // the rest of the overscan just after, to be measured before it is painted.
    private ItemRange Settle(ItemRange w)
    {
        var now = window.Peek();
        if (w.IsEmpty || now.IsEmpty)
        {
            return w;
        }

        var seen = VirtualWindow.Compute(sizes, scrollTop, Viewport, 0);
        var first = Math.Max(w.First, Math.Min(now.First, seen.First));
        var last = Math.Min(w.Last, Math.Max(now.Last, seen.Last));
        if (first == w.First && last == w.Last)
        {
            return w;
        }

        if (!restQueued)
        {
            restQueued = true;
            After(0, () =>
            {
                restQueued = false;
                Update();
            });
        }

        return new ItemRange(first, last);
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
    private void Update(bool settling = false)
    {
        // An app can hold on to a list that is off the page, and tell it to scroll or to refresh.
        if (disposed)
        {
            return;
        }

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
        if (settling)
        {
            w = Settle(w);
        }

        window.Value = w;
        topSpace.Value = new Length(w.IsEmpty ? 0 : sizes.OffsetOf(w.First));
        bottomSpace.Value = new Length(w.IsEmpty ? sizes.Total : sizes.Total - sizes.OffsetOf(w.Last + 1));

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
        if (scrollPending)
        {
            scrollVersion.Value++;
        }
    }

    private void WriteScroll(bool relative, double y)
    {
        // Relative to a scroll not sent yet: the same kind of scroll, that much further.
        scrollBy = relative && scrollPending ? scrollBy + y : y;
        scrollRelative = relative && (!scrollPending || scrollRelative);
        scrollPending = true;
    }

    private void SendScrollWrites()
    {
        if (!scrollPending)
        {
            return;
        }

        scrollPending = false;
        var y = scrollBy;

        // Where a page is scrolled to isn't known before its first scroll event.
        var relative = scrollRelative && (userScrolling || (ScrollsWithPage && !pageScrolled));
        if (relative)
        {
            carry += y;
            y = Math.Round(carry);
            carry -= y;
            asked += y;
            if (y == 0)
            {
                return;
            }
        }
        else
        {
            y = asked = Math.Max(0, y + (scrollRelative ? asked : origin));
            carry = 0;
        }

        scrollSent = true;
        if (ScrollsWithPage)
        {
            if (relative)
            {
                ScrollWindowBy(0, y);
            }
            else
            {
                ScrollWindowTo(0, y);
            }

            return;
        }

        // Positions here count from the list's start; scrollLeft counts the other way in a right-to-left list.
        var across = Horizontal ? (rightToLeft ? -y : y) : 0;
        var down = Horizontal ? 0 : y;
        if (relative)
        {
            scroller?.ScrollBy(across, down);
        }
        else
        {
            scroller?.ScrollTo(across, down);
        }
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

        // No more than there are, so that the sum stays a number whatever the setting.
        var more = Math.Max(0, Math.Min(OverscanCount, sizes.Count));
        var first = Math.Max(0, w.First - more);
        var last = Math.Min(sizes.Count - 1, w.Last + more);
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
    private Element HeaderElement(Slot content)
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

    /// <summary>A table's header row, measured: the rows start below it, so the end is that much further down.</summary>
    private Node TableHeaderElement(Slot content)
    {
        var element = El("thead", content);
        OnResize(element, rect =>
        {
            if (Math.Abs(rect.Height - tableHeaderHeight) >= 0.01)
            {
                tableHeaderHeight = rect.Height;
                Update();
            }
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
            style = Join(style, (Horizontal ? "margin-inline-start:" : "margin-top:") + Css.Px(Gap));
        }

        if (!kept && header)
        {
            style = Join(style, (Horizontal ? "position:sticky;z-index:1;inset-inline-start:" : "position:sticky;z-index:1;top:") + Css.Px(StickyOffset));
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

    private string SizeStyle(double px) => (Horizontal ? "width:" : "height:") + Css.Px(px);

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

        // The pages still loading, which are few: those that leave the view are cancelled.
        private readonly List<int> waiting = new();

        // The page that may hold the item looked for after Refresh, wanted wherever the view is; -1 for none.
        private int sought = -1;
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
            if (list.disposed)
            {
                return;
            }

            // As a new list does (SetList): held on, an earlier jump would take the view back to its index, off the item
            // that is found again.
            list.aligning = null;

            // With a key, the item at the top of the view is looked for in the new pages, and the view follows it.
            pendingAnchor = list.HasKey ? list.CaptureAnchor() : null;
            pendingAnchorPages = 2;
            Dispose();
            pages.Clear();
            waiting.Clear();
            sought = -1;
            loaded.Clear();
            list.indexOf.Clear();
            list.Groups?.Clear();
            pagesLoading.Value = 0;
            list.version.Value++;
            if (total > 0)
            {
                RequestAround(list.window.Peek());
            }
            else
            {
                // Nothing is known of the list, or it was empty: as when it was mounted.
                RequestPage(0);
            }
        }

        public override void RequestAround(ItemRange w)
        {
            if (total <= 0 || w.IsEmpty)
            {
                return;
            }

            var size = Math.Max(1, list.PageSize);
            var first = w.First / size;
            var last = Math.Min(w.Last, total - 1) / size;

            // A scrollbar dragged through a long list passes many pages: only those it stops at are worth the server's
            // time. One that was passed is asked for again when it comes back into view.
            for (var i = waiting.Count - 1; i >= 0; i--)
            {
                var page = waiting[i];
                if ((page < first || page > last) && page != sought && pages.Remove(page, out var loader))
                {
                    waiting.RemoveAt(i);
                    loader.Dispose();
                    pagesLoading.Value--;
                }
            }

            for (var page = first; page <= last; page++)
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

                    // A provider may not look at its token: what it brings late is of another list by now, or of none.
                    ct.ThrowIfCancellationRequested();
                    waiting.Remove(page);
                    Scheduler.Batch(() => PageLoaded(page * size, result));
                },
                () => pagesLoading.Value--,
                list.MaxAttempts,
                list.RetryDelayMs,
                () =>
                {
                    waiting.Remove(page);
                    pagesLoading.Value--;
                });
            pages[page] = loader;
            waiting.Add(page);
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

                // The sizes first: a total there is no room for leaves the list as it was.
                var next = Math.Max(0, page.TotalCount);
                list.sizes.Reset(next, list.SizeFor);
                total = next;
            }

            for (var j = 0; j < page.Items.Count && start + j < total; j++)
            {
                var index = start + j;
                loaded[index] = (page.Items, j);
                list.Groups?.Set(index, page.Items.IsHeaderAt(j));

                if (list.HasKey)
                {
                    list.indexOf[page.Items.KeyAt(j)] = index;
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
                    sought = guess / Math.Max(1, list.PageSize);
                    RequestPage(sought);
                }
            }

            if (grown < 0)
            {
                // The browser would do it too, but only after painting the end of the list with a gap above it.
                list.ClampScroll();
            }

            list.version.Value++;
            list.Update();
            list.ScrollToInitial();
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
                ? "position:sticky;z-index:1;width:0;flex:none;overflow:visible;inset-inline-start:" + Css.Px(list.StickyOffset)
                : "position:sticky;z-index:1;height:0;overflow:visible;top:" + Css.Px(list.StickyOffset);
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

        // Read where Items is, tracked: a list that tracks its own reads (SignalList, kept in a model and returned by a
        // getter that reads nothing reactive) then updates the view when it changes in place. A plain list tracks
        // nothing, so this costs it one call.
        Count = items.Count;
    }

    /// <summary>
    /// The count when the view took the list in. The list may change in place, and in an event handler the view follows
    /// after the handler: until then its keys and sizes are those of the list from before, and so is this.
    /// </summary>
    public override int Count { get; }

    // Null for an item that has left the list since: the change is about to be taken in, before anything is drawn.
    public override object? ItemAt(int index) => index < items.Count ? items[index] : null;

    public override object KeyAt(int index) =>
        key is not null ? key(items[index]) : (object?)items[index] ?? throw new InvalidOperationException("A null item needs a Key.");

    // An estimate often comes from data (a picture's width and height), so it can be anything. One that isn't a number
    // would make every offset after it none either, a tiny one would let every item into the view at once, and a huge one
    // would swallow the others' sizes in the sums, by rounding. No item is as tall as a million pixels.
    public override double EstimateAt(int index, double fallback) =>
        estimate is not null && index < items.Count && estimate(items[index]) is var size and >= 1 and <= 1_000_000 ? size : fallback;

    public override bool IsHeaderAt(int index) => isHeader is not null && isHeader(items[index]);
}
