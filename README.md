# NetWasm.UI.Contrib.Virtualization

Virtual lists, grids and masonry for [NetWasm.UI](https://github.com/matengo/NetWasm.UI): only what is in view is
rendered, items may have any size, and what the user is reading stays where it is while items load, change size, or are
added above and below. A community package, not part of NetWasm.UI.

> **Status: not published yet.** It needs NetWasm.UI 0.23.0 or later. It comes from the proposal in
> [matengo/NetWasm.UI#267](https://github.com/matengo/NetWasm.UI/issues/267). Names may change before 0.1.

```xml
<PackageReference Include="NwUi.Contrib.Virtualization" Version="0.1.0" />
```

In a `.nwui` template:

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

The `@using` line names the list of posts: a template can't give the item type of a component from a package on the tag
itself (NetWasm.UI 0.23). The same list in C#:

```csharp
using NetWasm.UI.Contrib;

new VirtualList<Post>
{
    Items = () => posts.Value,
    Key = p => p.Id,
    Label = "Posts",
    Row = new Slot<Post>(p => Div(H3(p.Title), P(p.Body))),
    Attributes = [Class("feed")],
}
```

The list is its own scroller, so give it a height: `.feed { height: 70vh }`. Rows are measured by their border box: put
space inside them (`padding`), not around them (`margin`).

## The three layouts

| | For | Items |
|---|---|---|
| `VirtualList<T>` | Feeds, tables, chats, carousels, grouped lists | One after another, down or sideways, each as large as its content |
| `VirtualGrid<T>` | Photos, products | Equal columns that follow the width; a line is as high as its tallest item |
| `VirtualMasonry<T>` | Boards of pictures | Columns of items of different heights, each item in the shortest one |

## What it adds to an app

One small app, published without the package (it shows its rows with `For`) and again with each layout. Release,
`NetWasmOptimization=Oz`, NetWasm.UI 0.23.0; the `.wasm` and the JavaScript together, in bytes:

| | Added | Added, Brotli |
|---|--:|--:|
| `VirtualMasonry` | 147,003 | 38,142 |
| `VirtualList` | 168,673 | 43,657 |
| `VirtualGrid` | 186,044 | 48,024 |
| All three, with paged data, load-more and group headers | 290,080 | 72,555 |

The app without the package is 356,236 bytes, 96,752 with Brotli. An app pays only for what it uses: one with a list
doesn't download the grid, the masonry, sticky group headers, paging or load-more unless it uses them.
[docs/size.md](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/size.md) has what each option
adds, and CI fails when a part grows past its limit.

## What stays still

By default, whatever is on screen stays at the same place on it when

- items are added or removed above, below, or both at once,
- an item above the view changes size (an image loads),
- the list is resized and its text wraps differently.

`AnchorMode` holds an edge instead: `Start` shows items added at the top as they come, and `End` follows the latest one,
as a chat does, until the user scrolls away. It holds a view that is at that edge: to take the user there first, scroll
to the first item, or to the last with `ScrollAlign.End`. After `ScrollToIndex` or `ScrollToKey` the target is held while
the sizes around it settle.

## More

- [The guide](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/guide.md): every option with an
  example, accessibility, right-to-left and translation, server rendering, limits.
- [Reactive items, or plain ones](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/reactive-lists.md):
  what an update costs each way, with an inbox as the example.
- [Size](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/size.md) and
  [speed](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/speed.md), measured.
- [The security review](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/security.md).
- [The example app](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/tree/main/samples/VirtualFeed): eleven demos,
  each with its source beside it.
- [Contributing](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/AGENTS.md): how to build, the checks
  every change needs, releasing.

The package ID is `NwUi.Contrib.Virtualization`, like NetWasm.UI's own `NwUi` packages: the `NetWasm.` prefix on nuget.org
belongs to the NetWasm toolchain. The repository, assembly and namespace (`NetWasm.UI.Contrib`) keep the NetWasm.UI name.

MIT license.
