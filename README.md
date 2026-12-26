# NetWasm.UI.Contrib.Virtualization

Virtual lists, grids and masonry for [NetWasm.UI](https://github.com/matengo/NetWasm.UI): only what is in view is
rendered, items may have any size, and what the user is reading stays where it is while items load, change size, or are
added above and below. A community package, not part of NetWasm.UI.

> **Status: not on NuGet yet.** 0.1.0 is being prepared; until then, [build it yourself](#install). It comes from the
> proposal in [matengo/NetWasm.UI#267](https://github.com/matengo/NetWasm.UI/issues/267). Until 1.0, a minor version may
> change the API; [CHANGELOG.md](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/CHANGELOG.md)
> lists what changes.

**Examples: [the live examples site](https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/)**: a feed, an inbox,
a chat, a table of 100,000 rows and seven more, each next to its source.

**Documentation: [the guide](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/guide.md)** and
[every option with its default](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/options.md).

**Using an AI coding agent?** Give it [llms-full.txt](https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/llms-full.txt)
(all the docs in one file) or the
[agent skill](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/tree/main/skills/nwui-contrib-virtualization),
and see [AI coding assistants](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/ai-assistants.md).

## When to use it

Use it when a page has hundreds of rows or more, or rows without a known end: feeds, logs, chats, search results, tables,
photo walls.

Don't use it for a short list. NetWasm.UI's own `For` is smaller, and the browser's find-in-page and printing see every
row. They see only the rendered rows of a virtual list. When the data has natural pages, plain paging links may serve
readers better.

## Install

It needs NetWasm.UI 0.23.0 or later. The package isn't on nuget.org yet, so build it and add the folder as a package
source:

```powershell
git clone https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization
cd NetWasm.UI.Contrib.Virtualization
dotnet pack src/NetWasm.UI.Contrib.Virtualization -c Release -o packages
dotnet nuget add source "$PWD/packages" --name virtualization
```

Then, in your app's folder:

```powershell
dotnet add package NwUi.Contrib.Virtualization
```

The package ID is `NwUi.Contrib.Virtualization`, like NetWasm.UI's own `NwUi` packages: the `NetWasm.` prefix on nuget.org
belongs to the NetWasm toolchain. The repository, assembly and namespace (`NetWasm.UI.Contrib`) keep the NetWasm.UI name.

## A first list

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
space inside them (`padding`) or between them (`Gap`), not around them (`margin`).

## The three layouts

| | For | Items |
|---|---|---|
| `VirtualList<T>` | Feeds, tables, chats, carousels, grouped lists | One after another, down or sideways, each as large as its content |
| `VirtualGrid<T>` | Photos, products | Equal columns that follow the width; a line is as high as its tallest item |
| `VirtualMasonry<T>` | Boards of pictures | Columns of items of different heights, each item in the shortest one |

## How it works

- **Only the view is rendered**, and 600 pixels around it. Two spacers stand for the rest, so the scrollbar is right.
- **Sizes are measured.** An item has an estimated size until it renders, and its real one after. Finding a place among
  them takes a few steps however many items there are.
- **What is on screen stays still** when items are added or removed above it, when one above it changes size, and when the
  list is resized. `AnchorMode` holds the start or the end instead: the end is what a chat needs.
- **Data can come from memory, in pages, or as "more"** (`Items`, `ItemsProvider`, `OnNearEnd`). A failed load is retried
  three times with growing waits, then waits for the user.
- **Items can be plain or reactive.** With `[Reactive]` properties a change updates what shows it, and nothing else runs:
  [what each costs](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/reactive-lists.md).
- **No JavaScript of its own**, and it works under the strict Content Security Policy NetWasm.UI recommends.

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
adds, and [docs/speed.md](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/speed.md) what
scrolling and updates cost.

## Accessibility

Items are articles of an ARIA feed, with their position and the total; a table is a real table. Page Down and Page Up move
from article to article, a focused item keeps its focus when it scrolls out of view, and a failed load is announced.
Right-to-left pages are laid out from the right. The examples are checked with axe in Chromium, Firefox and WebKit.
[More in the guide](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/guide.md#keyboard-and-screen-readers).

## Server rendering

A server render shows the first items at their estimated sizes, and loads nothing. The browser measures and carries on
from there. Paged data starts in the browser.

## Limits

- Browsers limit how tall an element can be: about 170,000 items of 100 pixels work in all of them.
- Find-in-page and printing see only what is rendered.
- Changing the list takes time in proportion to its length; scrolling doesn't.
- Not included: columns that virtualize sideways, dragging items, and a horizontal grid or masonry.

## Repository layout

- `src/NetWasm.UI.Contrib.Virtualization`: the package.
- `samples/Examples`: the examples site, published to GitHub Pages.
- `samples/InboxBench` and `samples/SizeProbe`: the apps behind the speed and size measurements.
- `tests/NetWasm.UI.Contrib.Virtualization.Tests`: unit tests with NwUi.Testing. `Docs*` holds the documentation's samples,
  so they keep compiling, and checks the options page against the API.
- `tests/e2e`: Playwright scripts for Chromium, Firefox and WebKit: every example, that nothing on screen moves in any
  painted frame, keyboard and focus, accessibility, window widths from 320 to 1920 pixels, and right-to-left.
- `tools`: the coverage and size checks, and `pages.mjs`, which prepares the site for GitHub Pages.
- `docs`: the documentation, with [the security review](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/docs/security.md).
- `skills/nwui-contrib-virtualization` and `llms.txt`: the docs for AI coding agents.
  [AGENTS.md](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/AGENTS.md) is for working on this
  repository: how to build and what each change needs.

## Releasing

`.github/workflows/release.yml` publishes when a `v*` tag is pushed, after every CI check passes on the tagged commit: it
pushes the package to NuGet, creates a GitHub release with the `.nupkg` and the changelog section, then deploys the
examples site. NuGet uses Trusted Publishing, so no API key is stored.
`.github/workflows/pages.yml` redeploys the site between releases.

The release job then waits for approval, in the workflow's run on GitHub (Review deployments): the `release` environment
names who can give it (Settings > Environments > release). Nothing is published before that.

For each release, first:

1. `VersionPrefix` in `Directory.Build.props` is the version (for `v0.2.0-preview.1`, `0.2.0`).
2. `CHANGELOG.md` has a `## [x.y.z] - yyyy-mm-dd` section; it becomes the release notes.
3. The lines in `PublicAPI.Unshipped.txt` move to `PublicAPI.Shipped.txt`.

The workflow refuses to publish if any of the three is missing. For the first release also set `OnNuGet` to `true` in
`Directory.Build.props`, and change this page's status and [Install](#install). Then tag the commit and push the tag:

```powershell
git tag -a vX.Y.Z -m "NwUi.Contrib.Virtualization X.Y.Z"
git push origin vX.Y.Z
```

After the first release, set `PackageValidationBaselineVersion` in the package's project file to the released version, so
the next pack fails on a breaking change against it.

## Security

Please report vulnerabilities privately; see
[SECURITY.md](https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/blob/main/SECURITY.md).

## License

MIT
