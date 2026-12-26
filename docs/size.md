# What the package adds to an app

Measured with `samples/SizeProbe`: one small app, published once without the package (it shows its rows with `For`) and
once for each part. Release, `NetWasmOptimization=Oz`, NetWasm.UI 0.23.0. The sizes are the app's `.wasm` and JavaScript,
with Brotli at its highest level. The app without the package is 356,236 bytes, 96,754 with Brotli.

| Part | Added | Added, Brotli |
|---|--:|--:|
| `VirtualMasonry` | 146,825 | 38,062 |
| `VirtualList` | 168,807 | 43,668 |
| `VirtualList` with items that have a `[Reactive]` property | 172,979 | 44,413 |
| `VirtualList` with group headers (`IsGroupHeader`) | 175,285 | 45,212 |
| `VirtualGrid` | 186,164 | 48,128 |
| `VirtualList` that loads more (`OnNearEnd`) | 200,423 | 51,412 |
| `VirtualList` with paged data (`ItemsProvider`) | 212,673 | 54,110 |
| All of it | 291,858 | 73,242 |

An app pays only for what it turns on. The grid is built on the list, so its size includes the list's.

CI publishes every one of these apps on each change. It fails when a part shows up in an app that didn't turn it on, or
when one adds more than `size-budget.json` allows, a little more than the size here.
