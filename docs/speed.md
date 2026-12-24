# What scrolling costs

Measured with `tests/e2e/scroll-speed.mjs` on the example app (Release, `NetWasmOptimization=Oz`) in headless Chromium,
on two performance cores (four threads) of a Core i7-12700K, December 2026. The mouse wheel turns 120 times, 120px each and 16 ms apart, three times
over; each line is the median round. The numbers depend on the machine: compare them with each other, not with yours.

| Demo | Items | Rows on the page | Script, ms per step | Layout, ms per step | All work, ms per step | Worst frame, ms |
|---|--:|--:|--:|--:|--:|--:|
| Feed | 10,000 | 13 | 0.59 | 0.22 | 2.41 | 16.8 |
| Page feed | 10,000 | 15 | 0.56 | 0.25 | 2.50 | 16.8 |
| Table | 100,000 | 58 | 0.64 | 0.63 | 3.76 | 16.8 |
| Grid | 20,000 | 55 | 0.52 | 0.23 | 2.47 | 16.8 |
| Masonry | 5,000 | 58 | 4.56 | 1.17 | 10.05 | 16.8 |
| Carousel | 10,000 | 13 | 0.52 | 0.21 | 2.15 | 16.8 |
| Contacts | 5,026 | 42 | 0.58 | 0.20 | 2.20 | 16.8 |

At 60 frames a second a frame has 16.7 ms, so no demo dropped one.

**Lists and grids** cost what the rows on the page cost: a scroll looks its place up in a tree of sizes, so the number of
items hardly matters.

**Masonry costs more, and more so with more items.** When tiles come into view and report their sizes, every item is
placed again, once per update. That is no trouble with the 5,000 items here; it hasn't been measured with more. For
tens of thousands of items, use a grid.
