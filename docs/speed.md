# What scrolling and updates cost

Measured in headless Chromium on two performance cores (four threads) of a Core i7-12700K, December 2026, with
NetWasm.UI 0.23.0 (Release, `NetWasmOptimization=Oz`). The numbers depend on the machine: compare them with each other,
not with yours.

## Scrolling

`tests/e2e/scroll-speed.mjs` on the examples site. The mouse wheel turns 120 times, 120px each and 16 ms apart, three
times over; each line is the median round.

| Demo | Items | Rows on the page | Script, ms per step | Layout, ms per step | All work, ms per step | Worst frame, ms |
|---|--:|--:|--:|--:|--:|--:|
| Feed | 10,000 | 13 | 0.53 | 0.24 | 2.47 | 16.8 |
| Page feed | 10,000 | 13 | 0.52 | 0.21 | 2.23 | 16.8 |
| Table | 100,000 | 58 | 0.73 | 0.61 | 3.78 | 16.8 |
| Grid | 20,000 | 55 | 0.43 | 0.19 | 2.02 | 16.8 |
| Masonry | 5,000 | 58 | 2.15 | 0.98 | 7.91 | 16.8 |
| Masonry | 50,000 | 58 | 2.29 | 1.04 | 8.74 | 16.8 |
| Carousel | 10,000 | 13 | 0.57 | 0.20 | 2.19 | 16.8 |
| Contacts | 5,026 | 42 | 0.56 | 0.18 | 2.13 | 16.8 |

At 60 frames a second a frame has 16.7 ms, so no demo dropped one.

**The number of items hardly matters.** A scroll looks its place up in a tree of sizes, and draws only what comes into
view.

**A masonry costs more per step than the others.** Its tiles come into view all along the scroll, and when some are
measured, the tiles around the view are placed again. Ten times the tiles make it about a tenth slower.

## Updates: reactive items and plain ones

`tests/e2e/inbox-speed.mjs` on `samples/InboxBench`: an inbox of mails that are plain records, or whose `Unread` and
`Starred` are `[Reactive]` properties ([what that means](reactive-lists.md)). The time is the click handler's with the
whole update, without the browser's layout; the median of 25 clicks, 7 for "all read". In brackets: the rows drawn.

| Mails | Kept as | Mark one read, ms | Star, ms | Delete, ms | Archive 20, ms | One arrives, ms | Mark all read, ms |
|--:|---|--:|--:|--:|--:|--:|--:|
| 1,000 | plain | 0.4 (1) | 0.3 (1) | 0.5 (1) | 1.0 (20) | 0.4 (1) | 0.7 (46) |
| 1,000 | reactive | 0.1 (0) | 0.1 (0) | 0.7 (1) | 1.0 (20) | 0.5 (1) | 0.2 (0) |
| 10,000 | plain | 1.0 (1) | 1.1 (1) | 1.3 (1) | 1.9 (20) | 1.2 (0) | 1.6 (46) |
| 10,000 | reactive | 0.2 (0) | 0.1 (0) | 1.3 (1) | 1.7 (20) | 1.0 (0) | 0.3 (0) |
| 50,000 | plain | 3.8 (1) | 3.7 (1) | 4.0 (1) | 4.5 (20) | 3.9 (0) | 4.7 (46) |
| 50,000 | reactive | 0.1 (0) | 0.1 (0) | 4.1 (1) | 4.5 (20) | 3.8 (0) | 0.8 (0) |

The browser's clock counts in steps of 0.1 ms, so differences that small mean nothing.

- **Changing a mail** costs the same in any inbox when it is reactive. With plain mails the list is read again, which
  takes longer the longer it is.
- **Adding and removing mails** costs the same either way, in proportion to the number of mails.
- **Memory** grows in large steps, so it says little: 7.6 MB for 1,000 mails and 8.3 MB for 10,000 either way. With
  50,000 the app took 19 MB with plain mails and 36 MB with reactive ones in this run.
