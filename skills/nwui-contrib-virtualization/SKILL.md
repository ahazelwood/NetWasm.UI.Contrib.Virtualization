---
name: nwui-contrib-virtualization
description: Show long lists, tables, chats, grids and masonry in a NetWasm.UI app by rendering only what is in view, with the NwUi.Contrib.Virtualization package. Use when a NetWasm.UI component shows hundreds of rows or more, needs infinite scrolling, paged data or a chat that follows its end, or when code uses VirtualList, VirtualGrid or VirtualMasonry.
---

# NwUi.Contrib.Virtualization

`VirtualList<T>`, `VirtualGrid<T>` and `VirtualMasonry<T>` render the items in view and measure them, so items may have
any size, and keep what is on screen still when others are added, removed or resized.

Full documentation: https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/llms-full.txt (one file), or
https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/guide.md. Live examples, each with its
source: https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/. For NetWasm.UI itself, see its skill
(`skills/netwasm-ui/SKILL.md` in matengo/NetWasm.UI) or https://matengo.github.io/NetWasm.UI/llms-full.txt.

## Setup

The package ID is `NwUi.Contrib.Virtualization`; the namespace is `NetWasm.UI.Contrib`, shared by all Contrib packages. It
needs NwUi 0.23.0 or later. If nuget.org doesn't have it yet, build it as the README's Install section says. Nothing goes in
`index.html` or `Program.cs`.

In a template, name the component with its item type in a `@using` line:

```razor
@using PostList = NetWasm.UI.Contrib.VirtualList<MyApp.Post>
<PostList class="feed" Label="Posts"
          Items="@(() => posts.Value)"
          Key="@(p => p.Id)">
    <template slot="Row" context="post">
        <h3>@post.Title</h3>
        <p>@post.Body</p>
    </template>
</PostList>
```

In C#:

```csharp
new VirtualList<Post>
{
    Items = () => posts.Value,
    Key = p => p.Id,
    Label = "Posts",
    Row = new Slot<Post>(p => Div(H3(p.Title), P(p.Body))),
    Attributes = [Class("feed")],
}
```

## Which options

| Need | Use |
|---|---|
| A table | `Layout = VirtualLayout.Table`, `TableHeader`; `Row` is the cells |
| A carousel | `Orientation = VirtualOrientation.Horizontal` |
| Sticky group headings | `IsGroupHeader`; headers are items with keys of their own |
| Data from a server with a total | `ItemsProvider`, `PageSize`, `Placeholder` |
| "Load more" without a total | `Items` with `OnNearEnd` and `HasMore` |
| A chat or a log | `AnchorMode = VirtualAnchorMode.End` |
| Scrolling with the page | `ScrollsWithPage = true` |
| Coming back to the same place | `GetState()` and `InitialState` |
| Equal columns | `VirtualGrid<T>`: `Cell`, `MinColumnWidth` or `Columns`, `Gap` |
| Different heights, packed | `VirtualMasonry<T>`: `Item`, `MinLaneWidth` or `Lanes`, `EstimatedSize` |

## Rules agents get wrong

1. **The component needs a height** (`.feed { height: 70vh }`), or `ScrollsWithPage`. Without one every row is rendered.
2. **No margins on rows.** Sizes are border boxes: use padding or `Gap`.
3. **`Items` is a function**, `() => posts.Value`, so a new list updates the view. Don't sort or filter in it: use a
   `Computed`.
4. **Set `Key` to a stable ID**, never the index.
5. **A list changed in place needs `Refresh()`**, and an item changed in place needs `[Reactive]` properties. Or set the
   signal to a new list with a new item.
6. **Jump after the change is rendered:** `Scheduler.AfterFlush(() => list.ScrollToIndex(...))`.
7. **`AnchorMode` holds an edge the view is at.** It doesn't go there: scroll first.
8. **Don't write a retry loop.** `OnNearEnd` and `ItemsProvider` retry three times and stop. Let the load throw.
9. **No `scroll-behavior: smooth`** on the scroller, or on the page with `ScrollsWithPage`.
10. **In NwUi.Testing nothing has a size.** Use `SetRect` and `Scroll` on `[data-virtual-list]`. In a browser test, scroll
    to an item before looking for it.
