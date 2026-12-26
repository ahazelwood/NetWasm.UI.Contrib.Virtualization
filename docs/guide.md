# Virtual lists, grids and masonry in NetWasm.UI

A page with ten thousand rows is slow because the browser lays out all of them. The three components here render the
rows in view and a margin around them, and keep the scrollbar right with sizes that are measured as rows come by.

- [Choosing a layout](#choosing-a-layout)
- [Items, keys and sizes](#items-keys-and-sizes)
- [Styling](#styling)
- [What stays still](#what-stays-still)
- [Moving the view](#moving-the-view)
- [Going back to a list](#going-back-to-a-list)
- [Group headers](#group-headers)
- [Paged data](#paged-data)
- [Loading more near the end](#loading-more-near-the-end)
- [A chat](#a-chat)
- [Scrolling with the page](#scrolling-with-the-page)
- [Tables](#tables)
- [Carousels](#carousels)
- [Grids](#grids)
- [Masonry](#masonry)
- [Keyboard and screen readers](#keyboard-and-screen-readers)
- [Languages and right-to-left](#languages-and-right-to-left)
- [Server rendering](#server-rendering)
- [Tests](#tests)
- [Performance advice](#performance-advice)
- [Troubleshooting](#troubleshooting)
- [Limits](#limits)

[Every option, with its default](options.md) is on a page of its own, and
[Reactive items, or plain ones](reactive-lists.md) is about items that change on screen. The
[live examples](https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/) show each part running next to its source.

The C# here assumes `using NetWasm.UI.Contrib;` and `using static NetWasm.UI.Html;`. In a `.nwui` template a `@using`
line names the list with its item type, every option is an attribute of the same name, every slot is a `<template>`, and
`@ref` gives the component for its methods:

```razor
@using PostList = NetWasm.UI.Contrib.VirtualList<MyApp.Post>
<PostList @ref="list" class="feed" Label="Posts"
          Items="@(() => posts.Value)"
          Key="@(p => p.Id)"
          Gap="@(8)">
    <template slot="Row" context="post">
        <h3>@post.Title</h3>
        <p>@post.Body</p>
    </template>
    <template slot="EmptyContent"><p>Nothing here yet.</p></template>
</PostList>
```

## Choosing a layout

| You have | Use |
|---|---|
| Posts, messages, search results, log lines | `VirtualList<T>` |
| Columns of data under a header | `VirtualList<T>` with `Layout = VirtualLayout.Table` |
| Cards side by side | `VirtualList<T>` with `Orientation = VirtualOrientation.Horizontal` |
| Items under headings (letters, dates) | `VirtualList<T>` with `IsGroupHeader` |
| Photos or products in equal columns | `VirtualGrid<T>` |
| Pictures of different heights, packed | `VirtualMasonry<T>` |
| Fewer than a hundred or so simple rows | NetWasm.UI's own `For`: it's smaller, and find-in-page sees every row |

## Items, keys and sizes

`Items` is a function that returns the list. It is read where signals are tracked, so setting a signal it reads updates
the view. Every read compares the keys of the new list with the old one, once: its cost grows with the list, and
scrolling's doesn't.

`Key` is an item's identity: two items of a list can't have the same. With one, a row keeps its component, its state and its measured size when items are added
before it or the item is replaced by a changed copy. Without one the item itself is the key: that suits values that
compare by content, and needs every item to be different.

A size is the row's border box, measured when it renders and again whenever it changes. Until then the list uses
`EstimatedSize`, or `DefaultSize` for all of them. The closer the estimate, the less the scrollbar moves while the user
scrolls. Nothing breaks when it is wrong, and an estimate that isn't a number from 1 to a million is replaced by `DefaultSize`:

```csharp
new VirtualList<Post>
{
    Items = () => posts.Value,
    Key = p => p.Id,
    EstimatedSize = p => p.HasImage ? 420 : 96,
    Row = new Slot<Post>(p => PostCard(p)),
}
```

For an ordinary `List<T>` changed in place, call `Refresh()` after the change: nothing tells the list otherwise.

## Styling

The component is its own scroller, so give it a height, with a class or a `style`. Without one it is as tall as its
content and never scrolls.

Rows are plain elements in normal flow (`<article>`, or `<tr>` in a table). Style them as any other, with one rule: put
space inside a row (`padding`) or between rows (`Gap`), not around one (`margin`), because margins aren't part of the
size that is measured.

`Header` and `Footer` scroll with the items, and `EmptyContent` shows when there are none. Each row has its index in
`data-index`.

## What stays still

By default whatever is on screen stays where it is on screen when

- items are added or removed above, below, or both at once,
- an item above the view changes size (its image loads),
- the list is resized and its text wraps differently.

`AnchorMode` holds an edge instead:

| `AnchorMode` | What it does |
|---|---|
| `None` | What is on screen stays, wherever the view is. |
| `Start` | A view at the start stays there: items added at the top come into view. |
| `End` | A view at the end stays there, as in a chat, until the user scrolls away. |

An edge is held only by a view that is at it. To take the user there first, scroll to the first item, or to the last one
with `ScrollAlign.End`. `AnchorMode` is read at each change, so it can be set later.

The browser's own scroll anchoring is off inside the component. Don't move its scroller with `scroll-behavior: smooth`.
With `ScrollsWithPage` the same goes for the page: a smooth `html` would animate the corrections.

## Moving the view

```csharp
list.ScrollToIndex(250);
list.ScrollToIndex(list.Count - 1, ScrollAlign.End);
var found = list.ScrollToKey(post.Id, ScrollAlign.Center);
```

The target is held in place while the rows around it are measured, until the user scrolls. `ScrollToKey` answers `false`
when no item has the key; an index outside the list throws an `ArgumentOutOfRangeException`.

An index is one in the list as the view has it. Right after changing the items, wait until the change is rendered:

```csharp
posts.Value = [.. posts.Value, post];
Scheduler.AfterFlush(() => list.ScrollToIndex(list.Count - 1, ScrollAlign.End));
```

`ScrollPaddingStart` and `ScrollPaddingEnd` keep room for a sticky toolbar over the list. `InitialItemIndex` starts at an
item. `OnRangeChanged` reports which items are rendered, `OnEdgesChanged` whether the view is at the start and at the
end, and `Window` and `IsScrolling` can be read as signals.

`ScrollSeekPlaceholder` shows something light instead of rows while the list is flung faster than `ScrollSeekVelocity`. It
is worth it only when rows are expensive to build.

## Going back to a list

`GetState()` returns the measured sizes and the item at the top of the view. Give it to the next list over the same
items, and the user finds the place they left:

```csharp
private static VirtualListState? left;

protected override Node Build()
{
    var list = new VirtualList<Post>
    {
        Items = () => posts.Value,
        Key = p => p.Id,
        InitialState = left,
        Row = new Slot<Post>(p => P(p.Title)),
    };
    OnCleanup(() => left = list.GetState());
    return list.Render();
}
```

It works with paged data too. The state holds your keys as they are, so keep it in memory, not in storage. When the item
that was at the top is gone, the list starts as usual.

## Group headers

`IsGroupHeader` says which items head a group. A header sticks to the top while its group is in view, and the next one
pushes it out:

```csharp
new VirtualList<ContactRow>
{
    Items = () => rows.Value,
    Key = r => r.Key,
    IsGroupHeader = r => r.IsHeader,
    Row = new Slot<ContactRow>(r => r.IsHeader ? H2(r.Text) : P(r.Text)),
}
```

Headers are items in the same list, so give them keys of their own, and a background, since rows pass below them.
`StickyOffset` lets them stick lower, under a toolbar. Not in a table.

## Paged data

`ItemsProvider` replaces `Items` when the data is on a server. It gets a start and a count, and answers with the items and
the total:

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

- **Pages load as they come into view.** The token is cancelled when a page leaves the view before
  it has loaded, on `Refresh()`, and when the list goes: pass it on, so the server can stop too. What a cancelled load
  still brings is ignored.
- **A page that fails** is tried `MaxAttempts` times (3), waiting `RetryDelayMs` (500) and then twice as long each time.
  Then its rows stay placeholders until `Refresh()`. When it is the first page there are no rows yet, so say what went
  wrong yourself: catch the error in the provider, show your message, and throw it on.
- **`Refresh()`** loads the pages around the view again. With a `Key` it finds the item that was at the top and keeps it
  there, also when the server added or removed some before it.
- **`TotalCount`** sets the length of the list, so take it from a server you trust
  ([why](security.md)).

## Loading more near the end

When there is no total, or only "the next page", keep `Items` and add `OnNearEnd`. It is called when the end comes within
`NearEndThreshold` pixels, one load at a time, with the same bounded retries. `HasMore` says when there is nothing left:

```csharp
new VirtualList<Post>
{
    Items = () => posts.Value,
    OnNearEnd = async ct => posts.Value = [.. posts.Value, .. await api.More(posts.Value.Count, ct)],
    HasMore = () => posts.Value.Count < total.Value,
    LoadError = new Slot<BoundedLoader>(loader =>
        Div(Attr("role", "alert"), "Laden fehlgeschlagen. ", Button(OnClick(loader.Retry), "Noch einmal"))),
}
```

After the last failed attempt an error row with a Retry button shows. `LoadError` replaces it, for another language or
look; it gets the loader, whose `Error` is what went wrong. A load that adds nothing isn't repeated until the list
changes. `NearEndLoader.State` tells a footer whether to say "Loading more…".

The grid and the masonry have the same options.

`BoundedLoader` is public because its rules suit any load: it tries, waits, tries again a limited number of times, and
then waits for `Retry()`.

## A chat

A chat is a list that holds its end, opens there, and loads older messages at the top:

```razor
@using MessageList = NetWasm.UI.Contrib.VirtualList<MyApp.Message>
<div>
    <MessageList @ref="chat" class="chat" Label="Chat"
                 Items="@(() => messages.Value)"
                 Key="@(m => m.Id)"
                 AnchorMode="@VirtualAnchorMode.End"
                 OnEdgesChanged="@((_, end) => atEnd.Value = end)">
        <template slot="Header"><button type="button" @onclick="LoadOlder">Older messages</button></template>
        <template slot="Row" context="message"><p>@message.Text</p></template>
    </MessageList>
    @if (!atEnd.Value) {
        <button type="button" @onclick="() => chat.ScrollToIndex(chat.Count - 1, ScrollAlign.End)">Jump to latest</button>
    }
</div>
```

A template has one root, hence the `<div>`. The chat opens at the latest message. New ones come into view while the user is at the end, and change nothing on screen once
the user has scrolled up to read. `LoadOlder` puts messages before the others, and the one being read stays where it is.

## Scrolling with the page

With `ScrollsWithPage = true` the component has no scrollbar of its own: it is as tall as its content, and the window's
position decides what is rendered. Content above and below it is fine, and may change size.

A sticky toolbar then covers the top of the window. Set `ScrollPaddingStart` to its height, so a jump lands below it, and
`StickyOffset` when group headers should stick under it.

## Tables

```razor
@using PeopleTable = NetWasm.UI.Contrib.VirtualList<MyApp.Person>
<PeopleTable class="people" Label="People"
             Items="@(() => people.Value)"
             Key="@(p => p.Id)"
             Layout="@VirtualLayout.Table"
             DefaultSize="@(34)">
    <template slot="TableHeader"><tr><th>Name</th><th>City</th></tr></template>
    <template slot="Row" context="person"><td>@person.Name</td><td>@person.City</td></template>
</PeopleTable>
```

A row's slot is its cells: the list makes the `<tr>`. For a sticky header, use `th { position: sticky; top: 0 }` and a
background. The browser sizes columns from the rows it has, so give them widths (`table-layout: fixed`) if they shouldn't
change while scrolling. A table has no `Gap` and no sticky group headers.

## Carousels

```csharp
new VirtualList<Post>
{
    Items = () => posts.Value,
    Key = p => p.Id,
    Orientation = VirtualOrientation.Horizontal,
    Gap = 12,
    DefaultSize = 280,
    Row = new Slot<Post>(p => PostCard(p)),
}
```

Sizes are widths here. Give the list a height; each item is as wide as its content. A horizontal list can't be a table or
scroll with the page.

## Grids

```razor
@using PhotoGrid = NetWasm.UI.Contrib.VirtualGrid<MyApp.Photo>
<PhotoGrid class="photos" Label="Photos"
           Items="@(() => photos.Value)"
           Key="@(p => p.Id)"
           MinColumnWidth="@(180)"
           Gap="@(8)"
           EstimatedLineSize="@(200)">
    <template slot="Cell" context="photo"><img src="@photo.Url" alt="@photo.Caption" loading="lazy" /></template>
</PhotoGrid>
```

`Columns` sets the number of columns. Left at 0, there are as many as fit at `MinColumnWidth`, and when the width changes
their number, the item at the top stays at the top. A line is as high as its tallest item. `ColumnCount` is the number
now, and `Lines` the list of lines behind the grid, for its state and edges.

Adding items before others moves them to other places in their lines, so their cells are rendered again and lose what they
kept in themselves (an open menu, typed text). Keep such state outside the cell.

## Masonry

```csharp
new VirtualMasonry<Photo>
{
    Items = () => photos.Value,
    Key = p => p.Id,
    MinLaneWidth = 220,
    Gap = 8,
    EstimatedSize = p => p.Height,
    Item = new Slot<Photo>(p => Img(Src(p.Url), Alt(p.Caption))),
}
```

Each item goes to the shortest lane. `Lanes` and `MinLaneWidth` work like the grid's columns. An item keeps its lane once
rendered, so items don't jump between lanes as pictures load; another number of lanes places them all again. Good
estimates matter more here than in a list, because they decide the lanes.

When items are added above the view, or turn out taller than estimated there, every lane on screen stays where it is. The
lanes rarely get the same amount, so the shorter ones start a little lower at the very top, until the next jump or a view
held at the start. Where the scrollbar is dragged to in a long masonry, the lanes start level a few tiles above the view.

A masonry is always vertical, in a box of its own.

## Keyboard and screen readers

- The items are in a `role="feed"` inside the scroller, each an `<article>` with `aria-posinset` and `aria-setsize` (-1
  while more can be loaded). The header, the footer and the error row are beside the feed, not in it. Name the feed with
  `Label`, and start each item with something that names it.
- A table is a real `<table>` with `aria-rowcount` and `aria-rowindex`. With a `Label` its scroller is a named region.
- The scroller takes focus, so the arrow keys scroll it.
- **Page Down** and **Page Up** move focus to the next and previous article, rendering one that isn't yet. The focused
  article stays put while others load around it, until the user scrolls. `FeedKeys = false` turns that off, for items that
  hold a text area.
- **Ctrl+Home** and **Ctrl+End** move focus to `BeforeFeed` and `AfterFeed`, when they are set.
- An item that has focus stays in the document while it is scrolled out of view, and keeps its focus when items are added
  before it.
- The error row is an alert, and `aria-busy` is true while a load runs.
- A masonry's reading order is the items' order, not lane by lane.

## Languages and right-to-left

The package's only text is the error row, which `LoadError` replaces. Placement follows the page's direction: on a
`dir="rtl"` page a horizontal list starts at the right and masonry lanes run from the right. The page can change direction
while a list is open.

What an item looks like is the app's: use CSS that follows the direction too (`margin-inline-start`, `text-align: start`,
`inset-inline-end`), not `left` and `right`. Give `Label` in the page's language. Positions for screen readers
(`aria-posinset`) are plain numbers, which each reads in its own language.

## Server rendering

A server render shows the first items, for `InitialViewport` (and `InitialWidth`) pixels, without measuring or loading:
`OnNearEnd` isn't called, and paged data shows nothing until the browser takes over. There the list measures its real size
and carries on. Set the two to the size most visitors will see, so that little changes.

## Tests

In `NwUi.Testing` nothing is laid out (`Rect` is in `NetWasm.UI.Dom`): the list has its `InitialViewport`, and items their estimates. Give elements sizes
and scroll them, and the list does what it would in a browser:

```csharp
using var r = TestRenderer.Render(new VirtualList<Post>
{
    Items = () => posts,
    Key = p => p.Id,
    DefaultSize = 100,
    Overscan = 0,
    Row = new Slot<Post>(p => P(p.Title)),
});
var scroller = r.Find("[data-virtual-list]");
r.SetRect(scroller, new Rect(0, 0, 400, 500));
r.Scroll(scroller, 0, 5000);

Assert.Equal("Post 50", r.Find("article").Text);
```

`r.AdvanceTime` runs the delays between retries. A masonry's scroller is `[data-virtual-masonry]`.

In a browser test, only what is in view is in the page: scroll to an item before looking for it.

## Performance advice

- **Give `EstimatedSize` when sizes differ a lot.** It is called for every item when the list changes, so keep it cheap.
- **Reserve room for images** (`aspect-ratio`, or `width` and `height`). The list holds its place when one loads, but the
  text below it on screen still moves.
- **Change a property, not the list**, where rows change often in a long list:
  [reactive items](reactive-lists.md) update without the list being read again.
- **Don't build the list in `Items`.** Sorting or filtering there runs at every read. Keep the result in a `Computed`.
- **Leave `Overscan` alone** unless you see blank rows. More of it means more rows to build and keep.
- [What scrolling and updates cost](speed.md) and [what the package adds to an app](size.md) have measurements.

## Troubleshooting

| What you see | Why, and what to do |
|---|---|
| Every row is rendered, or nothing scrolls | The component has no height. Set one, or use `ScrollsWithPage`. |
| Rows overlap or the end can't be reached | Rows have margins. Use padding or `Gap`. |
| The view jumps by small steps while scrolling | `scroll-behavior: smooth` on the scroller or the page. Remove it. |
| A changed item isn't redrawn | The same object is still in the list. Make what changes `[Reactive]`, or replace the item. |
| Nothing happens after adding to a `List<T>` | It tells nobody. Call `Refresh()`, or set a signal to a new list. |
| Rows lose typed text when items are added | There's no `Key`, or it isn't stable (an index). |
| A jump right after adding goes to the wrong row | The view still has the old list. Jump in `Scheduler.AfterFlush`. |
| "Set one of Items and ItemsProvider." | The list has both, or neither. |
| "A null item needs a Key." | An item is null, and there is no `Key` to tell it from others. |
| "The grid isn't rendered yet." | A grid scrolls only once it is on the page: call it from `OnMount`. |
| A template says it doesn't know the component's type | Name it with its item type in a `@using` line, as above. |

## Limits

- A browser limits how tall an element can be, or how wide in a horizontal list: about 17.9 million pixels in Firefox,
  and 33.5 million in Chromium (Chrome, Edge) and WebKit (Safari). That is some 170,000 items of 100 pixels in all of
  them, and 330,000 outside Firefox; a zoomed page can mean fewer. The package doesn't work around it. Each
  [example](https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/) shows how many of its items fit in the
  browser it runs in.
- Find-in-page and printing see only what is rendered.
- A change of `Items`, and a masonry's jump to an item, cost time in proportion to their number;
  [scrolling doesn't](speed.md).
