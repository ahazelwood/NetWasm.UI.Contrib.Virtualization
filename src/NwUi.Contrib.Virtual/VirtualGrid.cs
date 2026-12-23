using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace NwUi.Contrib.Virtual;

/// <summary>
/// A grid of items in equal columns that renders only the lines in view: a <see cref="VirtualList{T}"/> of lines, so
/// it keeps what is on screen still, scrolls to an item, loads more near the end and scrolls with the page as the list
/// does. Items in a line share its height (the tallest sets it); lines may differ.
/// </summary>
/// <remarks>
/// With <see cref="Columns"/> at 0 the number of columns follows the grid's width (<see cref="MinColumnWidth"/>), and a
/// change of width keeps the item at the top of the view there. Each item is an <c>&lt;article&gt;</c> of the feed.
/// </remarks>
public sealed class VirtualGrid<T> : Component
{
    private readonly Signal<int> columns = new(1);
    private readonly Signal<int> itemCount = new(0);
    private VirtualList<GridLine>? list;
    private VirtualAnchorMode anchorMode;

    /// <summary>The items (read in a tracked scope: a new list updates the view).</summary>
    public Func<IReadOnlyList<T>>? Items { get; set; }

    /// <summary>An item's identity; defaults to the item itself.</summary>
    public Func<T, object>? Key { get; set; }

    /// <summary>The number of columns; 0 (the default) for as many as fit at <see cref="MinColumnWidth"/>.</summary>
    public int Columns { get; set; }

    /// <summary>The narrowest a column gets when <see cref="Columns"/> is 0, in pixels.</summary>
    public double MinColumnWidth { get; set; } = 200;

    /// <summary>Space between columns and between lines, in pixels.</summary>
    public double Gap { get; set; }

    /// <summary>A line's height before it is measured.</summary>
    public double EstimatedLineSize { get; set; } = 240;

    /// <summary>The width assumed before the grid is measured, and on the server.</summary>
    public double InitialWidth { get; set; } = 1000;

    /// <summary>The viewport height assumed before the grid is measured, and on the server.</summary>
    public double InitialViewport { get; set; } = 800;

    /// <summary>How many pixels beyond each edge of the viewport are rendered.</summary>
    public double Overscan { get; set; } = 600;

    /// <summary>What stays still when items change (see <see cref="VirtualList{T}.AnchorMode"/>); may be set later.</summary>
    public VirtualAnchorMode AnchorMode
    {
        get => anchorMode;
        set
        {
            anchorMode = value;
            if (list is not null)
            {
                list.AnchorMode = value;
            }
        }
    }

    /// <summary>Scrolls with the page instead of in its own scroller (see <see cref="VirtualList{T}.ScrollsWithPage"/>).</summary>
    public bool ScrollsWithPage { get; set; }

    /// <summary>Space at the start of the view that <see cref="ScrollToIndex"/> keeps clear, in pixels.</summary>
    public double ScrollPaddingStart { get; set; }

    /// <summary>An item's content.</summary>
    public Slot<T>? Cell { get; set; }

    /// <summary>The grid's accessible name (<c>aria-label</c>).</summary>
    public string? Label { get; set; }

    /// <summary>
    /// The feed's keys (WAI-ARIA APG): Page Down and Page Up move focus to the next and previous item, from the one that
    /// has focus or holds it. On by default; turn it off when items hold controls that use those keys, such as a text area.
    /// </summary>
    public bool FeedKeys { get; set; } = true;

    /// <summary>
    /// Where Ctrl+Home moves focus out of the grid: this element, or its first focusable descendant. Without one,
    /// Ctrl+Home keeps its usual action. Read when the grid is built.
    /// </summary>
    public Element? BeforeFeed { get; set; }

    /// <summary>Like <see cref="BeforeFeed"/>, for Ctrl+End and an element after the grid.</summary>
    public Element? AfterFeed { get; set; }

    // The feed's keys, unless turned off, and the item that has focus or holds it (-1 for none).
    private FeedKeys? feedKeys;
    private int focusedItem = -1;

    /// <summary>Called when the end comes within <see cref="NearEndThreshold"/> pixels, to load more.</summary>
    public Func<CancellationToken, Task>? OnNearEnd { get; set; }

    /// <summary>How close to the end, in pixels, <see cref="OnNearEnd"/> is called.</summary>
    public double NearEndThreshold { get; set; } = 800;

    /// <summary>False once there is nothing more to load.</summary>
    public Func<bool>? HasMore { get; set; }

    /// <summary>Content before the first line, inside the scroller.</summary>
    public Slot? Header { get; set; }

    /// <summary>Content after the last line, inside the scroller.</summary>
    public Slot? Footer { get; set; }

    /// <summary>The number of columns now (a tracked read).</summary>
    public int ColumnCount => columns.Value;

    /// <summary>The indexes of the items rendered now, overscan included (a tracked read).</summary>
    public ItemRange Window
    {
        get
        {
            var lines = list?.Window ?? ItemRange.Empty;
            var n = columns.Value;
            if (lines.IsEmpty || list is null)
            {
                return ItemRange.Empty;
            }

            var count = itemCount.Value;
            return new ItemRange(lines.First * n, Math.Min(count - 1, (lines.Last * n) + n - 1));
        }
    }

    /// <summary>The list of lines behind the grid, for its state, edges and sizes.</summary>
    public VirtualList<GridLine>? Lines => list;

    /// <summary>Scrolls so that the line of item <paramref name="index"/> is at the start, center or end of the view.</summary>
    public void ScrollToIndex(int index, ScrollAlign align = ScrollAlign.Start)
    {
        if (list is null)
        {
            throw new InvalidOperationException("The grid isn't rendered yet.");
        }

        list.ScrollToIndex(index / Math.Max(1, columns.Peek()), align);
    }

    protected override Node Build()
    {
        var items = Items ?? throw new InvalidOperationException("Set Items.");
        columns.Value = Columns > 0 ? Columns : ColumnsFor(InitialWidth);
        var lines = list = new VirtualList<GridLine>
        {
            Items = () => ToLines(items(), columns.Value),
            Key = line => line.Key,
            DefaultSize = EstimatedLineSize,
            Gap = Gap,
            InitialViewport = InitialViewport,
            Overscan = Overscan,
            AnchorMode = AnchorMode,
            ScrollsWithPage = ScrollsWithPage,
            ScrollPaddingStart = ScrollPaddingStart,
            ItemElement = "div",
            PlainRows = true,
            Label = Label,
            OnNearEnd = OnNearEnd,
            NearEndThreshold = NearEndThreshold,
            HasMore = HasMore,
            Header = Header,
            Footer = Footer,
            Row = new Slot<GridLine>(RenderLine),
            Attributes = Attributes,

            // Its lines aren't articles: the grid's items are, and the grid has their keys.
            FeedKeys = false,
        };

        // The holder sits between the box the page gives the grid and the scroller: it takes the box's height, so a
        // scroller sized "height:100%" (as a list on its own would be) is sized by the page and doesn't grow to all
        // its lines. A grid that scrolls with the page has no box of its own to fill.
        var holder = Div(
            Attr("data-virtual-grid", string.Empty),
            ScrollsWithPage ? Spread() : Style("height:100%"),
            FeedKeys
                ? (feedKeys = new()).Listener(
                    () => focusedItem,
                    () => itemCount.Peek(),
                    index => index,
                    index => ScrollToIndex(index),
                    BeforeFeed,
                    AfterFeed)
                : Spread(),
            On("focusout", e =>
            {
                if (!e.RelatedInside)
                {
                    focusedItem = -1;
                }
            }),
            lines.Render());
        if (Columns <= 0)
        {
            OnResize(holder, rect =>
            {
                var next = ColumnsFor(rect.Width);
                if (rect.Width <= 0 || next == columns.Peek())
                {
                    return;
                }

                // The item at the top of the view stays there: its line is another one at another column count.
                var top = lines.TopIndex * columns.Peek();
                columns.Value = next;
                if (top > 0)
                {
                    Scheduler.AfterFlush(() =>
                    {
                        var count = items().Count;
                        if (top < count)
                        {
                            lines.ScrollToIndex(top / next);
                        }
                    });
                }
            });
        }

        return holder;
    }

    private int ColumnsFor(double width) => Math.Max(1, (int)Math.Floor((width + Gap) / (Math.Max(1, MinColumnWidth) + Gap)));

    private object KeyOf(T item) => Key is { } key ? key(item) : item ?? throw new InvalidOperationException("A null item needs a Key.");

    // O(n): one line per `columns` items, keyed by the first item's key, so a line that keeps its items keeps its row.
    private GridLine[] ToLines(IReadOnlyList<T> items, int columnCount)
    {
        var n = Math.Max(1, columnCount);
        itemCount.Value = items.Count;
        var lines = new GridLine[(items.Count + n - 1) / n];
        for (var i = 0; i < lines.Length; i++)
        {
            var start = i * n;
            var cells = new T[Math.Min(n, items.Count - start)];
            for (var j = 0; j < cells.Length; j++)
            {
                cells[j] = items[start + j];
            }

            lines[i] = new GridLine(KeyOf(cells[0]), start, cells);
        }

        return lines;
    }

    private string LineStyle() =>
        "display:grid;grid-template-columns:repeat(" + columns.Value.ToString(CultureInfo.InvariantCulture) + ",minmax(0,1fr))"
        + (Gap > 0 ? ";column-gap:" + Gap.ToString("0.###", CultureInfo.InvariantCulture) + "px" : string.Empty);

    private string SetSize() =>
        HasMore?.Invoke() ?? OnNearEnd is not null ? "-1" : itemCount.Value.ToString(CultureInfo.InvariantCulture);

    private Content RenderLine(GridLine line)
    {
        var cells = new Content[line.Cells.Count];
        for (var j = 0; j < cells.Length; j++)
        {
            var index = line.Start + j;
            var item = line.Cells[j];
            var article = El(
                "article",
                Attr("tabindex", "0"),
                Attr("data-index", index.ToString(CultureInfo.InvariantCulture)),
                Attr("aria-posinset", (index + 1).ToString(CultureInfo.InvariantCulture)),
                Attr("aria-setsize", SetSize),
                On("focusin", () => focusedItem = index),
                Cell is { } cell ? cell.With(item) : Text(item?.ToString() ?? string.Empty));
            feedKeys?.Rendered(index, article);
            cells[j] = article;
        }

        return Div(Style(LineStyle), Spread(cells));
    }

    /// <summary>A line of a <see cref="VirtualGrid{T}"/>: the items from <see cref="Start"/>.</summary>
    public sealed class GridLine : IEquatable<GridLine>
    {
        internal GridLine(object key, int start, IReadOnlyList<T> cells)
        {
            Key = key;
            Start = start;
            Cells = cells;
        }

        /// <summary>The first item's key.</summary>
        public object Key { get; }

        /// <summary>The index of the first item.</summary>
        public int Start { get; }

        /// <summary>The items of the line, left to right.</summary>
        public IReadOnlyList<T> Cells { get; }

        // Lines with the same items at the same place are the same row, so a new list keeps the rows that didn't change.
        public bool Equals(GridLine? other)
        {
            if (other is null || other.Start != Start || other.Cells.Count != Cells.Count)
            {
                return false;
            }

            for (var j = 0; j < Cells.Count; j++)
            {
                if (!EqualityComparer<T>.Default.Equals(Cells[j], other.Cells[j]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as GridLine);

        public override int GetHashCode() => Key.GetHashCode();
    }
}
