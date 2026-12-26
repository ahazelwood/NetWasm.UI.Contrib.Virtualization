# Security review

Of version 0.1.0 before its release, December 2026: the package's code, the examples site and the workflows, read in full.

## The package

| Question | Answer |
|---|---|
| Can an item's text become HTML or script? | No. The package creates elements and sets text and attributes through NetWasm.UI; it never sets HTML. What a `Row`, `Cell` or `Item` slot renders is the app's. |
| Can data reach a `style` attribute? | Only as numbers, written by the package in a fixed format. No text from an item, a key or a page is part of a style. |
| Can data choose an element? | No. `ItemElement` and `SpacerElement` name tags, and are the app's own settings: don't take them from user input. |
| Does it need a weaker Content Security Policy? | No script of its own, no `eval`. It sets inline `style` attributes, as NetWasm.UI's `Style` does, so a policy with a `style-src` needs `'unsafe-inline'` there (or in `style-src-attr`). The browser tests run under the `script-src` NetWasm.UI documents (`'self' 'wasm-unsafe-eval' blob:`); `blob:` is there for the NetWasm runtime, not for this package. |
| Does it contact anything? | No. Data comes from the app's `Items`, `ItemsProvider` and `OnNearEnd`. |
| Does it store anything? | No. `GetState()` returns an object the app keeps; it holds the items' keys. |
| Can a failing server make it loop? | No. Each load is tried at most `MaxAttempts` times with growing delays, then waits for the user or the app: for the Retry button near the end, for `Refresh()` with paged data. A load that adds nothing isn't repeated. |
| Can it leak an error's text? | The default error row has a fixed text. The error is on `BoundedLoader.Error` for the app. |
| Can a late answer show old data? | No. A page load that was cancelled, by `Refresh()`, by leaving the view or because the list went, is ignored also when the provider doesn't look at its token. |
| Can sizes from data break it? | No. An estimate that isn't a number from 1 to a million pixels is replaced by `DefaultSize`: smaller ones would let every item into the view at once, and huge ones would swallow the sizes of the others by rounding. |
| Can a server that changes between two pages break it? | No. An item that is in two pages is shown by its key where the last one put it, and a list that got shorter lets go of what is past its end. Two items with one key in `Items` are an error of the app, which NetWasm.UI reports. |

**What is left to the app.** `ItemsPage.TotalCount` comes from the app's server and the list keeps at least 16 bytes for each item
it announces, more for a moment with a `Key`, so a wrong count of a billion uses up the page's memory. Take pages from a server you trust, or check the
count. This affects only the user's own tab.

## The examples site

Its data is made in the page. The source next to each demo comes from files published with the site, whose names are fixed
in the app, and is shown as text. The site runs under a Content Security Policy with Trusted Types: where a browser has them, a
plain string can't be set as `innerHTML`, only the templates NetWasm.UI compiled. It uses `localStorage` for one setting: whether the timing strip is open.

## Building and releasing

Only `NwUi` is a dependency of the package. The workflows have read-only permission except where a release or the example
site is published. The job that publishes a release builds nothing: it takes the package another job built without the
right to publish. NuGet publishing uses a short-lived token, so no key is stored. Actions are pinned to commits, and the
browser tests' tools to a lock file.
