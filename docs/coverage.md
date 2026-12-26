# What the unit tests don't reach

`coverage.json` has the lowest coverage a change may have. This is what is left, and why.

## Lines

- **`VirtualListCore.Settle`, no window before or after.** Rows were measured, so there were rows; the check is there in
  case the list was emptied between the measurement and the update that follows it.
- **`MasonryCore.PlaceStyle`, a tile whose item has left the list.** A list change takes the tile away in the same update,
  before its style is asked for again. If that order ever changed, the tile would be hidden instead of failing.

## One side of a branch

- **Something that isn't there yet, or not any more:** the scroller, a spacer, the header's box, the loader, the grid's
  list. They are fields filled in while the component is built, and nothing calls these places before that.
  (`VirtualListCore.SendScrollWrites`, `OnScroll`, `ReadDirection` and the resize handlers; `MasonryCore.SendScrollWrites`;
  `VirtualGrid.Refocus`; `NearEndLoads.Failed` and `Dispose`.)
- **A key that is no longer in the list:** a measurement, a focused tile or a held item, when its item leaves in the same
  update. (`MasonryCore.LaneAt`, `Measured` and `CaptureAnchor`; `VirtualListCore.Measured` and `Realign`.)
- **An article that isn't rendered after a jump to it** (`FeedKeys.Focus`), **or was already replaced by another under the
  same key** (`FeedKeys.Rendered`): the next update renders the one and cleans up the other in the order expected. The
  checks keep a missing one from being an error.
- **Patterns the compiler splits in more ways than they are written in:** `is A or B` in `BoundedLoader.IsBusy` and
  `NearEndLoads.Busy`, and comparing records (`MasonryCore.Entry`).

## Only in a browser

These have unit tests, but what they are for shows only where a browser lays out the page: `tests/e2e/examples-e2e.mjs`
checks them in Chromium, Firefox and WebKit.

- Nothing on screen moves in any painted frame while rows are measured for the first time.
- A feed that scrolls with the page holds the article that Page Down moved to. The test host gives window listeners their
  events last, also those in the capture phase, so there the same key lets the article go.
- Scroll positions a browser rounds to its own pixels don't add up to a drift.
