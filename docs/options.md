# Options and types

Every public type of the package, in the namespace `NetWasm.UI.Contrib`. A dash means not set. Sizes are in CSS pixels.
How the parts work together is in [the guide](guide.md).

## VirtualList<T>

A list, a table or a carousel.

| Option | Default | What it is |
|---|---|---|
| `Items` | – | A function that returns the items. It is read where signals are tracked. Set this or `ItemsProvider`. |
| `ItemsProvider` | – | Loads the items a page at a time: [paged data](guide.md#paged-data). |
| `PageSize` | `50` | How many items `ItemsProvider` is asked for at once. |
| `Key` | – | An item's identity, different for every item. Without one: the item itself, or its index with `ItemsProvider`. |
| `EstimatedSize` | – | An item's size in pixels before it is measured. Without one: `DefaultSize`. |
| `DefaultSize` | `120` | The size of an item without an estimate, or not loaded yet. |
| `Overscan` | `600` | How many pixels beyond each edge of the view are rendered. |
| `OverscanCount` | `0` | How many more items are rendered on each side. |
| `MaxItemCount` | `0` | The most rows rendered at once, those nearest the view. 0 is no limit. |
| `InitialViewport` | `800` | The height assumed before the list is measured, and on the server. |
| `InitialItemIndex` | `0` | The item at the top when the list first shows. |
| `InitialState` | – | What `GetState()` returned: [going back to a list](guide.md#going-back-to-a-list). |
| `AnchorMode` | `None` | [What stays still](guide.md#what-stays-still) when items change. May be set later. |
| `ScrollsWithPage` | `false` | Scrolls with the page instead of in a box. |
| `Layout` | `Feed` | `Feed` for articles, `Table` for table rows. |
| `Orientation` | `Vertical` | `Vertical`, or `Horizontal` for items side by side. |
| `Gap` | `0` | Pixels between items. Not in a table. |
| `ScrollPaddingStart` | `0` | Pixels at the start of the view that a jump keeps clear, for a sticky toolbar. |
| `ScrollPaddingEnd` | `0` | The same at the end. |
| `IsGroupHeader` | – | Which items are [sticky headers](guide.md#group-headers) of those after them. Not in a table. |
| `StickyOffset` | `0` | How far from the top, in pixels, headers stick. |
| `ScrollSeekPlaceholder` | – | Shown instead of rows while the list is scrolled fast; gets the index. |
| `ScrollSeekVelocity` | `4000` | The speed, in pixels a second, above which it shows. |
| `ScrollIdleMs` | `150` | How long without a scroll until `IsScrolling` is false. |
| `Row` | – | A row's content. In a table: its cells. |
| `Placeholder` | – | A row's content while its page loads; gets the index. |
| `EmptyContent` | – | Shown when there are no items. |
| `Header` | – | Content before the rows that scrolls with them. |
| `Footer` | – | Content after the rows. |
| `TableHeader` | – | In a table: the content of its `<thead>`. |
| `ItemElement` | – | The tag of a row. Without one: `article`, or `tr` in a table. |
| `SpacerElement` | – | The tag of the two spacers. Without one: `div`, or `tr` in a table. |
| `OnNearEnd` | – | Loads more when the end comes near: [loading more](guide.md#loading-more-near-the-end). |
| `NearEndThreshold` | `800` | How near, in pixels. |
| `HasMore` | – | False once there is nothing more to load. |
| `MaxAttempts` | `3` | The most attempts for one load, the first included. Also for pages. |
| `RetryDelayMs` | `500` | The wait before the second attempt; each later one is twice as long. |
| `LoadError` | – | Shown after the last failed attempt. Without one: a row in English with a Retry button. |
| `Label` | – | The accessible name. |
| `FeedKeys` | `true` | Page Down and Page Up move focus from article to article. |
| `BeforeFeed` | – | The element Ctrl+Home moves focus to. Read when the list is built. |
| `AfterFeed` | – | The element Ctrl+End moves focus to. Read when the list is built. |
| `OnRangeChanged` | – | Called with the rendered range when it changes. |
| `OnEdgesChanged` | – | Called with "at the start" and "at the end" when either changes. |

| Member | What it is |
|---|---|
| `Count` | The number of items. With `ItemsProvider`, 0 until the first page has arrived. |
| `Window` | The rendered `ItemRange` (tracked: reading it in a binding follows it). |
| `IsAtStart` | Whether the view is at the start. |
| `IsAtEnd` | Whether the view is at the end. |
| `IsScrolling` | Whether the list is being scrolled (tracked). |
| `IsSeeking` | Whether rows are replaced by `ScrollSeekPlaceholder`. |
| `NearEndLoader` | The `BoundedLoader` behind `OnNearEnd`, or null without it. |
| `Sizes` | The `SizeIndex` of measured and estimated sizes, for diagnostics and tests. |
| `ScrollToIndex(index, align)` | Scrolls to an item. An index outside the list throws. `Start` shows the top of the item, also of a last one taller than the view; `End` with the last item goes to the end of the list. |
| `ScrollToKey(key, align)` | Scrolls to the item with that key; false when there is none. |
| `Refresh()` | Reads the items again: a list changed in place, or the pages around the view. |
| `GetState()` | The sizes and the place, for `InitialState`. |

## VirtualGrid<T>

Items in equal columns.

| Option | Default | What it is |
|---|---|---|
| `Items` | – | A function that returns the items. It is read where signals are tracked. |
| `Key` | – | An item's identity, different for every item. Without one: the item itself. |
| `Columns` | `0` | The number of columns. 0 is as many as fit at `MinColumnWidth`. |
| `MinColumnWidth` | `200` | The narrowest a column gets when `Columns` is 0, in pixels. |
| `Gap` | `0` | Pixels between columns and between lines. |
| `EstimatedLineSize` | `240` | A line's height before it is measured. |
| `InitialWidth` | `1000` | The width assumed before the grid is measured, and on the server. |
| `InitialViewport` | `800` | The height assumed then. |
| `Overscan` | `600` | How many pixels beyond each edge of the view are rendered. |
| `AnchorMode` | `None` | [What stays still](guide.md#what-stays-still) when items change. May be set later. |
| `ScrollsWithPage` | `false` | Scrolls with the page instead of in a box. |
| `ScrollPaddingStart` | `0` | Pixels at the start of the view that a jump keeps clear. |
| `Cell` | – | An item's content. |
| `Header` | – | Content before the first line that scrolls with the items. |
| `Footer` | – | Content after the last line. |
| `OnNearEnd` | – | Loads more when the end comes near. |
| `NearEndThreshold` | `800` | How near, in pixels. |
| `HasMore` | – | False once there is nothing more to load. |
| `MaxAttempts` | `3` | The most attempts for one load, the first included. |
| `RetryDelayMs` | `500` | The wait before the second attempt; each later one is twice as long. |
| `LoadError` | – | Shown after the last failed attempt. Without one: a row in English with a Retry button. |
| `Label` | – | The accessible name. |
| `FeedKeys` | `true` | Page Down and Page Up move focus from item to item. |
| `BeforeFeed` | – | The element Ctrl+Home moves focus to. Read when the grid is built. |
| `AfterFeed` | – | The element Ctrl+End moves focus to. Read when the grid is built. |

| Member | What it is |
|---|---|
| `ColumnCount` | The number of columns now (tracked). |
| `Window` | The `ItemRange` of the items rendered now (tracked). |
| `Lines` | The `VirtualList` of `GridLine`s behind the grid, for its state, edges and sizes. Null before it is rendered. |
| `ScrollToIndex(index, align)` | Scrolls to the line of an item, aligned as in `VirtualList`. Once the grid is rendered. |

### GridLine

A line of the grid, the item type of `Lines`.

| Member | What it is |
|---|---|
| `Start` | The index of its first item. |
| `Cells` | Its items. |
| `Key` | Its identity: that of its first item. |

## VirtualMasonry<T>

Items of different heights, each in the shortest lane.

| Option | Default | What it is |
|---|---|---|
| `Items` | – | A function that returns the items. It is read where signals are tracked. |
| `Key` | – | An item's identity, different for every item. Without one: the item itself. |
| `Lanes` | `0` | The number of lanes. 0 is as many as fit at `MinLaneWidth`. |
| `MinLaneWidth` | `240` | The narrowest a lane gets when `Lanes` is 0, in pixels. |
| `Gap` | `0` | Pixels between lanes and between items in a lane. |
| `EstimatedSize` | – | An item's height in pixels before it is measured. Without one: `DefaultSize`. |
| `DefaultSize` | `240` | The height of an item without an estimate. |
| `Overscan` | `600` | How many pixels beyond each edge of the view are rendered. |
| `InitialWidth` | `1000` | The width assumed before the masonry is measured, and on the server. |
| `InitialViewport` | `800` | The height assumed then. |
| `AnchorMode` | `None` | [What stays still](guide.md#what-stays-still) when items change. May be set later. |
| `Item` | – | An item's content. |
| `OnNearEnd` | – | Loads more when the bottom of the shortest lane comes near. |
| `NearEndThreshold` | `800` | How near, in pixels. |
| `HasMore` | – | False once there is nothing more to load. |
| `MaxAttempts` | `3` | The most attempts for one load, the first included. |
| `RetryDelayMs` | `500` | The wait before the second attempt; each later one is twice as long. |
| `LoadError` | – | Shown after the last failed attempt. Without one: a row in English with a Retry button. |
| `Label` | – | The accessible name. |
| `FeedKeys` | `true` | Page Down and Page Up move focus from item to item. |
| `BeforeFeed` | – | The element Ctrl+Home moves focus to. Read when the masonry is built. |
| `AfterFeed` | – | The element Ctrl+End moves focus to. Read when the masonry is built. |

| Member | What it is |
|---|---|
| `LaneCount` | The number of lanes now. |
| `Count` | The number of items. |
| `Rendered` | The indexes of the items rendered now, in order. |
| `ContentHeight` | The height of the tallest lane. |
| `NearEndLoader` | The `BoundedLoader` behind `OnNearEnd`, or null without it. |
| `PlaceOf(index)` | An item's `Lane` and its `Top` in pixels. |
| `ScrollToIndex(index)` | Scrolls so that an item is at the top of the view. With `AnchorMode` `End`, the last item takes the view to the end of the longest lane. |

## Choices

| Type | Values |
|---|---|
| `VirtualAnchorMode` | `None`, `Start`, `End` |
| `VirtualLayout` | `Feed`, `Table` |
| `VirtualOrientation` | `Vertical`, `Horizontal` |
| `ScrollAlign` | `Start`, `Center`, `End`: where in the view a jump puts the item |
| `LoadState` | `Idle`, `Loading`, `Waiting` (for the next attempt), `Failed` |

## ItemsProvider<T>

The delegate behind paged data: `Task<ItemsPage<T>> (int start, int count, CancellationToken cancellationToken)`.

## ItemsPage<T>

| Member | What it is |
|---|---|
| `Items` | The items from `start` on. Fewer than `count` at the end of the data. |
| `TotalCount` | How many items there are in all. |

## ItemRange

A range of indexes. Compares by value.

| Member | What it is |
|---|---|
| `First` | The first index. |
| `Last` | The last index, included. |
| `Count` | How many there are. |
| `IsEmpty` | Whether there are none. |
| `Empty` | The range without any. |
| `Contains(index)` | Whether an index is in it. |

## VirtualListState

| Member | What it is |
|---|---|
| `TopKey` | The key of the item that was at the top, or null. |
| `TopOffset` | How far, in pixels, the view was into that item. |
| `MeasuredCount` | How many items had been measured. |

## BoundedLoader

A load that is retried a limited number of times: `new BoundedLoader(load, succeeded, maxAttempts: 3, firstDelayMs: 500,
failed)`. The list uses it for `OnNearEnd`, and an app can for its own loads.

| Member | What it is |
|---|---|
| `Start()` | Loads, unless a load is running. |
| `Retry()` | Starts over after `Failed`. |
| `State` | A `LoadState` (tracked). |
| `IsBusy` | Whether a load runs or waits for its next attempt. |
| `Error` | What the last attempt failed with, or null. |
| `Attempts` | How many attempts were made. |
| `MaxAttempts` | The most attempts in a row. |
| `FirstDelayMs` | The wait before the second. |
| `DelayBefore(next)` | The wait before a given attempt. |
| `Dispose()` | Cancels the load and its retries. |

## SizeIndex

The sizes of a list of items, and the way from an index to an offset and back in logarithmic time.

| Member | What it is |
|---|---|
| `Count` | The number of items. |
| `Total` | The sum of their sizes. |
| `SizeAt(index)` | One item's size. |
| `OffsetOf(index)` | Where an item starts. |
| `IndexAt(offset)` | Which item is at an offset. |
| `Set(index, size)` | Changes a size and returns the difference. |
| `Add(size)` | Adds an item at the end. |
| `Reset(newCount, sizeAt)` | Starts again with other items. |

## VirtualWindow

What a list renders and where it scrolls, as functions of a `SizeIndex`.

| Member | What it is |
|---|---|
| `Compute(sizes, scrollTop, viewport, overscan)` | The items to render. |
| `ScrollTopFor(sizes, index, viewport, align)` | Where to scroll for an item. |
