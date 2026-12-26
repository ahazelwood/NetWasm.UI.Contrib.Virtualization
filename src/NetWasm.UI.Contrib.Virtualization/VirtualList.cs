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
/// A list that renders only the items in view, plus a margin, for long lists whose items differ in size and whose sizes
/// are not known before they render (a feed of posts with and without images). Each rendered row is measured and its
/// size kept, so the scroll height is right and scrolling to an item lands on it.
/// </summary>
/// <remarks>
/// <para>
/// The element is its own scroller: give it a height (a class or <c>style</c>). Rows are elements in normal flow
/// between two spacers (<c>&lt;article&gt;</c>s in a <c>role="feed"</c> element, or table rows with
/// <see cref="VirtualLayout.Table"/>), so a row can be any height and use ordinary CSS. Rows are measured by their
/// border box: put spacing inside them (padding), not in margins.
/// </para>
/// <para>
/// What is on screen stays still while sizes settle and items come and go: when an item above the view changes size
/// (an image loads) or items are added or removed above it, the list scrolls by as much. <see cref="AnchorMode"/> can
/// pin the view to the start or the end instead. A focused row stays in the document while it is scrolled out of the
/// window, so keyboard and screen reader users keep their place.
/// </para>
/// <para>
/// With <see cref="ScrollsWithPage"/> the list has no scroller of its own and scrolls with the page, as a feed usually
/// does; content above and below it on the page is fine.
/// </para>
/// <para>
/// <see cref="Orientation"/> lays the items out in a row that scrolls sideways (a carousel). <see cref="IsGroupHeader"/>
/// makes some items sticky group headers, and <see cref="ScrollSeekPlaceholder"/> shows light placeholders while the
/// list is scrolled fast. <see cref="GetState"/> and <see cref="InitialState"/> bring a list back as the user left it.
/// For grids and masonry layouts see <see cref="VirtualGrid{T}"/> and <see cref="VirtualMasonry{T}"/>.
/// </para>
/// <para>
/// Scroll the list with <see cref="ScrollToIndex"/> or <see cref="ScrollToKey"/>. The list tells the user's scrolling
/// from its content moving by the user's input (wheel, touch, keys, pointer), so an app that scrolls the element (or,
/// with <see cref="ScrollsWithPage"/>, the page) itself is not taken for the user: a view held at an edge by
/// <see cref="AnchorMode"/> stays held.
/// </para>
/// </remarks>
public sealed class VirtualList<T> : Component
{
    // Everything but the conversions lives in the core, compiled once for all item types.
    private readonly VirtualListCore core = new();
    private Func<IReadOnlyList<T>>? items;
    private ItemsProvider<T>? itemsProvider;
    private Func<T, object>? key;
    private Func<T, double>? estimatedSize;
    private Func<T, bool>? isGroupHeader;
    private Slot<T>? row;

    /// <summary>The items, for a list held in memory (read in a tracked scope: a new list updates the view).</summary>
    public Func<IReadOnlyList<T>>? Items
    {
        get => items;
        set
        {
            items = value;
            core.Items = value is null ? null : () => Source(value());
        }
    }

    /// <summary>Loads the items a page at a time instead of <see cref="Items"/>, for remote or very large lists.</summary>
    public ItemsProvider<T>? ItemsProvider
    {
        get => itemsProvider;
        set
        {
            itemsProvider = value;
            // Made only here: an app with its items in memory doesn't ship the paging.
            core.Paged = value is null ? null : new VirtualListCore.PagedItems(core, (start, count, ct) => LoadPage(value, start, count, ct));
        }
    }

    /// <summary>The page size for <see cref="ItemsProvider"/>.</summary>
    public int PageSize
    {
        get => core.PageSize;
        set => core.PageSize = value;
    }

    /// <summary>
    /// An item's identity. A row keeps its component and its measured size while its key stays, also when items are
    /// added above it. Defaults to the item itself; with <see cref="ItemsProvider"/>, rows are keyed by index unless a
    /// key is given, and with one <see cref="Refresh"/> finds the item at the top of the view again after items were
    /// added or removed before it (Blazor's <c>ItemComparer</c>).
    /// </summary>
    public Func<T, object>? Key
    {
        get => key;
        set
        {
            key = value;
            core.HasKey = value is not null;
        }
    }

    /// <summary>An item's size before it is measured. Defaults to <see cref="DefaultSize"/>.</summary>
    public Func<T, double>? EstimatedSize
    {
        get => estimatedSize;
        set
        {
            estimatedSize = value;
        }
    }

    /// <summary>The estimated size of an item without <see cref="EstimatedSize"/>, or not yet loaded (Blazor's <c>ItemSize</c>).</summary>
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

    /// <summary>How many items beyond <see cref="Overscan"/> are rendered on each side (Blazor's <c>OverscanCount</c>).</summary>
    public int OverscanCount
    {
        get => core.OverscanCount;
        set => core.OverscanCount = value;
    }

    /// <summary>The most rows rendered at once, 0 for no limit; the rows nearest the view are kept.</summary>
    public int MaxItemCount
    {
        get => core.MaxItemCount;
        set => core.MaxItemCount = value;
    }

    /// <summary>The viewport height assumed before the list is measured, and on the server.</summary>
    public double InitialViewport
    {
        get => core.InitialViewport;
        set => core.InitialViewport = value;
    }

    /// <summary>The item to show at the top once the list is in the browser (Blazor's <c>InitialItemIndex</c>).</summary>
    public int InitialItemIndex
    {
        get => core.InitialItemIndex;
        set => core.InitialItemIndex = value;
    }

    /// <summary>
    /// What stays still when items change: by default what is on screen. <see cref="VirtualAnchorMode.Start"/> keeps a
    /// view at the start of the list there (new items added at the top come into view), and
    /// <see cref="VirtualAnchorMode.End"/> keeps a view at the end there (a chat or a log). Read whenever items change,
    /// so it may be set later.
    /// </summary>
    public VirtualAnchorMode AnchorMode
    {
        get => core.AnchorMode;
        set => core.AnchorMode = value;
    }

    /// <summary>
    /// Scrolls with the page instead of in its own scroller (react-virtuoso's <c>useWindowScroll</c>): the list takes
    /// the height of its items, and the window's scroll position and height decide what is rendered. Each scroll reads
    /// the list's place on the page once, so content above it may change size or move.
    /// </summary>
    public bool ScrollsWithPage
    {
        get => core.ScrollsWithPage;
        set => core.ScrollsWithPage = value;
    }

    /// <summary>A feed of articles (the default) or the rows of a table.</summary>
    public VirtualLayout Layout
    {
        get => core.Layout;
        set => core.Layout = value;
    }

    /// <summary>
    /// Down (the default) or sideways: <see cref="VirtualOrientation.Horizontal"/> lays the items out in a row that
    /// scrolls horizontally, each as wide as its content. Not with <see cref="VirtualLayout.Table"/> or
    /// <see cref="ScrollsWithPage"/>.
    /// </summary>
    public VirtualOrientation Orientation
    {
        get => core.Orientation;
        set => core.Orientation = value;
    }

    /// <summary>Space between items, in pixels (a margin before each item but the first). Not with a table.</summary>
    public double Gap
    {
        get => core.Gap;
        set => core.Gap = value;
    }

    /// <summary>
    /// Space at the start of the view that <see cref="ScrollToIndex"/> keeps clear, in pixels: the height of a sticky
    /// header or toolbar over the list's top, so the item lands below it (CSS <c>scroll-padding-top</c>).
    /// </summary>
    public double ScrollPaddingStart
    {
        get => core.ScrollPaddingStart;
        set => core.ScrollPaddingStart = value;
    }

    /// <summary>Space at the end of the view that <see cref="ScrollToIndex"/> keeps clear, in pixels.</summary>
    public double ScrollPaddingEnd
    {
        get => core.ScrollPaddingEnd;
        set => core.ScrollPaddingEnd = value;
    }

    /// <summary>
    /// Which items head a group (a letter in a contact list, a date in a log). A header sticks to the top of the view
    /// while its group is in view, and the next one slides over it. Give headers a background. Not with a table. With
    /// <see cref="ItemsProvider"/>, a header is known once its page has loaded.
    /// </summary>
    public Func<T, bool>? IsGroupHeader
    {
        get => isGroupHeader;
        set
        {
            isGroupHeader = value;
            // Made only here: an app that never sets this doesn't ship sticky headers.
            core.Groups = value is null ? null : new VirtualListCore.GroupHeaders(core);
        }
    }

    /// <summary>How far from the top of the view, in pixels, group headers stick (below a sticky toolbar).</summary>
    public double StickyOffset
    {
        get => core.StickyOffset;
        set => core.StickyOffset = value;
    }

    /// <summary>
    /// Shown instead of an item's row while the list is scrolled faster than <see cref="ScrollSeekVelocity"/> (a fling,
    /// a scrollbar drag): a light placeholder of the item's known size, so fast scrolling doesn't build rows nobody
    /// reads. It gets the item's index. Off when not set (react-virtuoso's <c>scrollSeekConfiguration</c>).
    /// </summary>
    public Slot<int>? ScrollSeekPlaceholder
    {
        get => core.ScrollSeekPlaceholder;
        set => core.ScrollSeekPlaceholder = value;
    }

    /// <summary>
    /// The speed, in pixels per second, above which <see cref="ScrollSeekPlaceholder"/> is shown; rows come back once the
    /// speed drops below a quarter of it, or scrolling stops.
    /// </summary>
    public double ScrollSeekVelocity
    {
        get => core.ScrollSeekVelocity;
        set => core.ScrollSeekVelocity = value;
    }

    /// <summary>
    /// How long, in milliseconds, the list goes without a scroll event before <see cref="IsScrolling"/> is false again;
    /// also the span the scroll speed is measured over.
    /// </summary>
    public int ScrollIdleMs
    {
        get => core.ScrollIdleMs;
        set => core.ScrollIdleMs = value;
    }

    /// <summary>
    /// What <see cref="GetState"/> saved: the list starts with those sizes, and with the item that was at the top of
    /// the view where it was (instead of <see cref="InitialItemIndex"/>), as long as that item is still in the list.
    /// </summary>
    public VirtualListState? InitialState
    {
        get => core.InitialState;
        set => core.InitialState = value;
    }

    // For VirtualGrid: a row is a line of items, each its own article, so the row itself is only layout.
    internal bool PlainRows
    {
        set => core.PlainRows = value;
    }

    // The item at the top of the view.
    internal int TopIndex => core.TopIndex;

    internal Func<(object Key, double Shift)[], (int Which, int Row)>? Locate
    {
        set => core.Locate = value;
    }

    internal void MoveFocusTo(object? rowKey) => core.MoveFocusTo(rowKey);

    internal void KeepScroll() => core.KeepScroll();

    internal void Reveal(int index) => core.Reveal(index);

    /// <summary>The tag of the two spacers; defaults to <c>div</c>, or <c>tr</c> in a table (Blazor's <c>SpacerElement</c>).</summary>
    public string? SpacerElement
    {
        get => core.SpacerElement;
        set => core.SpacerElement = value;
    }

    /// <summary>The tag of a row; defaults to <c>article</c>, or <c>tr</c> in a table.</summary>
    public string? ItemElement
    {
        get => core.ItemElement;
        set => core.ItemElement = value;
    }

    /// <summary>With <see cref="VirtualLayout.Table"/>: the content of the table's <c>&lt;thead&gt;</c>.</summary>
    public Slot? TableHeader
    {
        get => core.TableHeader;
        set => core.TableHeader = value;
    }

    /// <summary>A row's content.</summary>
    public Slot<T>? Row
    {
        get => row;
        set
        {
            row = value;
            core.Row = value is null ? null : item => value.With((T)item!);
        }
    }

    /// <summary>What a row shows while its item loads (<see cref="ItemsProvider"/>); it gets the item's index.</summary>
    public Slot<int>? Placeholder
    {
        get => core.Placeholder;
        set => core.Placeholder = value;
    }

    /// <summary>Shown when the list has no items (Blazor's <c>EmptyContent</c>).</summary>
    public Slot? EmptyContent
    {
        get => core.EmptyContent;
        set => core.EmptyContent = value;
    }

    /// <summary>
    /// Shown after the rows when <see cref="OnNearEnd"/> failed every attempt; it gets the loader, whose
    /// <see cref="BoundedLoader.Retry"/> starts over. A default row in English with a Retry button when not set.
    /// </summary>
    public Slot<BoundedLoader>? LoadError
    {
        get => core.LoadError;
        set => core.LoadError = value;
    }

    /// <summary>Called when the end of the list comes within <see cref="NearEndThreshold"/> pixels, to load more.</summary>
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

    /// <summary>How close to the end, in pixels, <see cref="OnNearEnd"/> is called.</summary>
    public double NearEndThreshold
    {
        get => core.NearEndThreshold;
        set => core.NearEndThreshold = value;
    }

    /// <summary>False once there is nothing more to load: <see cref="OnNearEnd"/> isn't called, and the size is known.</summary>
    public Func<bool>? HasMore
    {
        get => core.HasMore;
        set => core.HasMore = value;
    }

    /// <summary>The most attempts for one load (<see cref="OnNearEnd"/>, a page), the first included.</summary>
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

    /// <summary>Content before the rows, inside the scroller, that scrolls with them (a title).</summary>
    public Slot? Header
    {
        get => core.Header;
        set => core.Header = value;
    }

    /// <summary>Content after the rows, inside the scroller (a "loading more" line, an end-of-feed note).</summary>
    public Slot? Footer
    {
        get => core.Footer;
        set => core.Footer = value;
    }

    /// <summary>Called when the rendered window changes, with the new one (for prefetching, analytics, a position label).</summary>
    public Action<ItemRange>? OnRangeChanged
    {
        get => core.OnRangeChanged;
        set => core.OnRangeChanged = value;
    }

    /// <summary>Called when the view reaches or leaves an edge: whether it is at the start, and at the end.</summary>
    public Action<bool, bool>? OnEdgesChanged
    {
        get => core.OnEdgesChanged;
        set => core.OnEdgesChanged = value;
    }

    /// <summary>The indexes rendered now, overscan included (a tracked read).</summary>
    public ItemRange Window => core.Window;

    /// <summary>The number of items (in <see cref="ItemsProvider"/> mode, 0 until the first page arrives).</summary>
    public int Count => core.Count;

    /// <summary>The sizes, measured or estimated: for diagnostics and tests.</summary>
    public SizeIndex Sizes => core.Sizes;

    /// <summary>The loader behind <see cref="OnNearEnd"/>, or null without it.</summary>
    public BoundedLoader? NearEndLoader => core.NearEndLoader;

    /// <summary>True while the view is at the start of the list.</summary>
    public bool IsAtStart => core.IsAtStart;

    /// <summary>True while the view is at the end of the list.</summary>
    public bool IsAtEnd => core.IsAtEnd;

    /// <summary>True while the list is being scrolled, until <see cref="ScrollIdleMs"/> pass without a scroll (a tracked read).</summary>
    public bool IsScrolling => core.IsScrolling;

    /// <summary>True while rows are replaced by <see cref="ScrollSeekPlaceholder"/>.</summary>
    public bool IsSeeking => core.IsSeeking;

    /// <summary>
    /// The list as the user sees it now: the measured sizes, and which item is at the top of the view and how far into
    /// it. Pass it to <see cref="InitialState"/> of a new list over the same items (after navigating back) to show it as
    /// it was. Keys are kept as they are, so it is for the app's lifetime, not for storage.
    /// </summary>
    public VirtualListState GetState() => core.GetState();

    /// <summary>Scrolls so that item <paramref name="index"/> is at the start, center or end of the view.</summary>
    /// <remarks>
    /// The index is in the list as the view has it. Right after changing <see cref="Items"/>, the view gets the new list
    /// when the change is rendered: jump from <c>Scheduler.AfterFlush</c> to an index of the new list.
    /// </remarks>
    public void ScrollToIndex(int index, ScrollAlign align = ScrollAlign.Start) => core.ScrollToIndex(index, align);

    /// <summary>Scrolls to the item with <paramref name="key"/>; false when there is none.</summary>
    public bool ScrollToKey(object key, ScrollAlign align = ScrollAlign.Start) => core.ScrollToKey(key, align);

    /// <summary>
    /// Reads the items again: the list of <see cref="Items"/> (for a list changed in place), or the pages of
    /// <see cref="ItemsProvider"/>, which are loaded again around the view (Blazor's <c>RefreshDataAsync</c>).
    /// </summary>
    public void Refresh() => core.Refresh();

    protected override Node Build()
    {
        core.Attributes = Attributes;
        return core.Render();
    }

    // The functions are read when a list or page arrives, so they may be set in any order.
    private ListSource<T> Source(IReadOnlyList<T> list) => new(list, key, estimatedSize, isGroupHeader);

    private async Task<ItemSource.Page> LoadPage(ItemsProvider<T> provider, int start, int count, CancellationToken cancellationToken)
    {
        var page = await provider(start, count, cancellationToken);
        return new ItemSource.Page(Source(page.Items), page.TotalCount);
    }
}

/// <summary>What a <see cref="VirtualList{T}"/> keeps still when its items change (as Blazor's <c>VirtualizeAnchorMode</c>).</summary>
[Flags]
public enum VirtualAnchorMode
{
    /// <summary>What is on screen stays still, wherever the view is.</summary>
    None = 0,

    /// <summary>A view at the start of the list stays there: items added at the top come into view.</summary>
    Start = 1,

    /// <summary>A view at the end of the list stays there, as in a chat or a log, until the user scrolls away.</summary>
    End = 2,
}

/// <summary>Which way a <see cref="VirtualList{T}"/> runs.</summary>
public enum VirtualOrientation
{
    /// <summary>Items one below another, scrolling down.</summary>
    Vertical = 0,

    /// <summary>Items side by side, scrolling sideways.</summary>
    Horizontal = 1,
}

/// <summary>
/// A <see cref="VirtualList{T}"/> as the user left it (<see cref="VirtualList{T}.GetState"/>): its measured sizes and
/// where the view was, for <see cref="VirtualList{T}.InitialState"/>.
/// </summary>
public sealed class VirtualListState
{
    internal VirtualListState(object? topKey, double topOffset, int topIndex, (object Key, double Size, double Width)[] sizes)
    {
        TopKey = topKey;
        TopOffset = topOffset;
        TopIndex = topIndex;
        Sizes = sizes;
    }

    /// <summary>The key of the item at the top of the view, or null for an empty list.</summary>
    public object? TopKey { get; }

    /// <summary>How far the view started below that item's top, in pixels.</summary>
    public double TopOffset { get; }

    /// <summary>How many items had been measured.</summary>
    public int MeasuredCount => Sizes.Length;

    // Where that item was: with pages, the one to look for it in.
    internal int TopIndex { get; }

    internal (object Key, double Size, double Width)[] Sizes { get; }
}

/// <summary>How a <see cref="VirtualList{T}"/> lays out its rows.</summary>
public enum VirtualLayout
{
    /// <summary><c>&lt;article&gt;</c>s in a <c>role="feed"</c> element (the ARIA feed pattern).</summary>
    Feed = 0,

    /// <summary>The rows of a <c>&lt;tbody&gt;</c>, with an optional <c>&lt;thead&gt;</c>.</summary>
    Table = 1,
}
