# What the package adds to an app

Measured with `samples/SizeProbe`: one small app, published once without the package (it shows its rows with `For`) and
once for each part. Release, `NetWasmOptimization=Oz`, NetWasm.UI 0.23.0. The sizes are the app's `.wasm` and JavaScript,
with Brotli at its highest level. The app without the package is 356,236 bytes, 96,753 with Brotli.

| Part | Added | Added, Brotli |
|---|--:|--:|
| `VirtualMasonry` | 142,970 | 36,900 |
| `VirtualList` | 168,372 | 43,532 |
| `VirtualList` with group headers (`IsGroupHeader`) | 174,850 | 44,996 |
| `VirtualGrid` | 185,708 | 47,852 |
| `VirtualList` that loads more (`OnNearEnd`) | 199,965 | 51,236 |
| `VirtualList` with paged data (`ItemsProvider`) | 210,017 | 53,361 |
| All of it | 285,333 | 71,539 |

An app pays only for what it turns on. The grid is built on the list, so its size includes the list's.

CI publishes every one of these apps on each change. It fails when a part shows up in an app that didn't turn it on, or
when one adds more than `size-budget.json` allows, which is the size here plus 3%.
