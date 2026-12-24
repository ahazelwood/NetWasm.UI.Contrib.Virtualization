# What the package adds to an app

Measured with `samples/SizeProbe`: one small app, published once without the package (it shows its rows with `For`) and
once for each part. Release, `NetWasmOptimization=Oz`, NetWasm.UI 0.23.0. The sizes are the app's `.wasm` and JavaScript,
with Brotli at its highest level. The app without the package is 356,236 bytes, 96,752 with Brotli.

| Part | Added | Added, Brotli |
|---|--:|--:|
| `VirtualMasonry` | 147,003 | 38,142 |
| `VirtualList` | 168,673 | 43,657 |
| `VirtualList` with items that have a `[Reactive]` property | 172,845 | 44,387 |
| `VirtualList` with group headers (`IsGroupHeader`) | 175,151 | 45,160 |
| `VirtualGrid` | 186,044 | 48,024 |
| `VirtualList` that loads more (`OnNearEnd`) | 200,266 | 51,293 |
| `VirtualList` with paged data (`ItemsProvider`) | 210,366 | 53,538 |
| All of it | 290,080 | 72,555 |

An app pays only for what it turns on. The grid is built on the list, so its size includes the list's.

CI publishes every one of these apps on each change. It fails when a part shows up in an app that didn't turn it on, or
when one adds more than `size-budget.json` allows, which is the size here plus 3%.
