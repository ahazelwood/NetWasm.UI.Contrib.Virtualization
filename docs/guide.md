# Guide

The examples are in C# and assume `using NetWasm.UI.Contrib;` and `using static NetWasm.UI.Html;`. In a `.nwui` template
a `@using` line names the list with its item type (`@using PostList = NetWasm.UI.Contrib.VirtualList<MyApp.Post>`),
every option is an attribute of the same name (`Gap="@(8)"`, `OnNearEnd="@LoadMore"`), every slot a `<template>`
(`<template slot="Row" context="post">`), and `@ref="list"` gives the list for its methods. The
[example app](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/tree/main/samples/VirtualFeed) is written that way:
each demo is a `.nwui` file with its C# beside it.

## Items

`Items` is read where signals are tracked, so setting a signal it reads updates the view. `Key` is an item's identity:
with one, a row keeps its component, its state and its measured size when items are added before it. Without one the item
itself is the key, which suits records and other values that compare by content, and needs every item to be different.

`EstimatedSize` gives an item's size before it is measured (`DefaultSize` for all of them). The closer it is, the less
the scrollbar moves while the user scrolls. Nothing breaks when it is wrong; an estimate that isn't a positive number is
replaced by `DefaultSize`.

For an ordinary list changed in place, call `Refresh()`. Items whose properties are signals update on screen without
the list being read again: see [Reactive items, or plain ones](reactive-lists.md).

## Paged data

```csharp
new VirtualList<Person>
{
    ItemsProvider = async (start, count, ct) =>
    {
        var page = await api.GetPeople(start, count, ct);
        return new ItemsPage<Person>(page.People, page.Total);
    },
    PageSize = 50,
    Key = p => p.Id,
    Row = new Slot<Person>(p => Text(p.Name)),
    Placeholder = new Slot<int>(i => Text("…")),
}
```

Pages load as they come into view. A page that fails is tried `MaxAttempts` times (3), waiting `RetryDelayMs` (500) and
then twice as long each time, and then left as placeholders until `Refresh()`. `Refresh()` loads the pages around the view
again; with a `Key` it finds the item that was at the top and keeps it there when the server added or removed some
before it.

## Loading more near the end

`OnNearEnd` is called when the end comes within `NearEndThreshold` pixels, one load at a time, with the same bounded
retries. `HasMore` says when there is nothing left. After the last failed attempt an error row with a Retry button
shows; `LoadError` replaces it, for another language or look:

```csharp
OnNearEnd = async ct => posts.Value = [.. posts.Value, .. await api.More(posts.Value.Count, ct)],
HasMore = () => posts.Value.Count < total.Value,
LoadError = new Slot<BoundedLoader>(loader =>
    Div(Attr("role", "alert"), "Laden fehlgeschlagen. ", Button(OnClick(loader.Retry), "Noch einmal"))),
```

A load that adds nothing isn't repeated until the list changes. The grid and the masonry have the same options.

## Moving the view

- `ScrollToIndex(index, align)` and `ScrollToKey(key, align)`; `ScrollPaddingStart` and `ScrollPaddingEnd` keep room for
  a sticky toolbar.
- Right after changing the items, jump from `Scheduler.AfterFlush`, when the view has the new list.
- `InitialItemIndex` starts at an item. `GetState()` and `InitialState` bring a list back as the user left it, with
  paged data too.
- `AnchorMode` says what stays still when items change; see the README.

## Layouts of a list

- `Layout = VirtualLayout.Table` renders `<tr>`s in a `<table>`, with `TableHeader` for its `<thead>`.
- `Orientation = VirtualOrientation.Horizontal` runs sideways. Not with a table or `ScrollsWithPage`.
- `ScrollsWithPage = true` scrolls with the page instead of in a box; content above and below the list is fine.
- `IsGroupHeader` makes some items sticky headers of the items after them. Not in a table.
- `Gap` is the space between items, `Header` and `Footer` content that scrolls with them, `EmptyContent` what shows
  without items.
- `ScrollSeekPlaceholder` shows a light stand-in while the list is flung faster than `ScrollSeekVelocity`.

## Grid and masonry

`VirtualGrid<T>` takes `Columns`, or as many as fit at `MinColumnWidth`. `VirtualMasonry<T>` takes `Lanes` or
`MinLaneWidth` in the same way. A masonry item keeps its lane once rendered, so items don't jump between lanes as
pictures load; another number of lanes places them all again.

When items are added above the view, or turn out taller than estimated there, every lane on screen stays where it is.
The lanes rarely get the same amount, so the shorter ones start a little lower at the very top of the masonry, until the
next jump or a view held at the start. Where the scrollbar is dragged to in a long masonry, the lanes start level a few
tiles above the view.

## Accessibility

- The items are in a `role="feed"` inside the scroller, each an `<article>` with `aria-posinset` and `aria-setsize` (-1
  while more can be loaded). The header, the footer and the error row are beside the feed, not in it. Give the feed a
  name with `Label`.
- A table is a real `<table>` with `aria-rowcount` and `aria-rowindex`. Its scroller takes focus, so the arrow keys scroll
  it, and with a `Label` it is a named region.
- Page Down and Page Up move focus to the next and previous article, rendering one that isn't yet. An article that isn't
  wholly in view goes to the start of it, and the focused one stays put while others load around it, until the user
  scrolls. `FeedKeys = false` turns that off, for items that hold a text area. Ctrl+Home and Ctrl+End move focus to
  `BeforeFeed` and `AfterFeed` when they are set.
- An item that has focus stays in the document while it is scrolled out of view, and keeps its focus when items are
  added before it.
- The error row is an alert. `aria-busy` is true while a load runs.
- A masonry's reading order is the items' order, not lane by lane.

## Languages and right-to-left

The package's only text is the error row, which `LoadError` replaces. Placement follows the page's direction: on a
`dir="rtl"` page a horizontal list starts at the right and masonry lanes run from the right.

## Server rendering

A server render shows the first items, for `InitialViewport` (and `InitialWidth`) pixels, without measuring or loading:
`OnNearEnd` isn't called and paged data shows nothing until the browser takes over.

## Limits

- A browser limits how tall an element can be (about 17 million pixels in Firefox, 33 million in Chromium and
  WebKit): some 170,000 items of 100 pixels for all of them. The package doesn't work around it.
- In a grid, adding items before others moves them to other places in their lines, so their cells are rendered again and
  lose what they kept in themselves (an open menu, typed text). Keep such state outside the cell. Rows of a list and
  tiles of a masonry are kept.
- Find-in-page finds only what is rendered.
- A change of `Items`, and a masonry's jump to an item, cost time in proportion to their number;
  [scrolling doesn't](speed.md).
