# Security review

Of version 0.1.0 before its release, December 2026: the package's code, the examples site and the workflows, read in full.

## The package

| Question | Answer |
|---|---|
| Can an item's text become HTML or script? | No. The package creates elements and sets text and attributes through NetWasm.UI; it never sets HTML. What a `Row`, `Cell` or `Item` slot renders is the app's. |
| Can data reach a `style` attribute? | Only as numbers, written by the package in a fixed format. No text from an item, a key or a page is part of a style. |
| Can data choose an element? | No. `ItemElement` and `SpacerElement` name tags, and are the app's own settings: don't take them from user input. |
| Does it need a weaker Content Security Policy? | No script of its own, no `eval`. It sets inline `style` attributes, as NetWasm.UI's `Style` does. The browser tests run under the `script-src` NetWasm.UI documents (`'self' 'wasm-unsafe-eval' blob:`); `blob:` is there for the NetWasm runtime, not for this package. |
| Does it contact anything? | No. Data comes from the app's `Items`, `ItemsProvider` and `OnNearEnd`. |
| Does it store anything? | No. `GetState()` returns an object the app keeps; it holds the items' keys. |
| Can a failing server make it loop? | No. Each load is tried at most `MaxAttempts` times with growing delays, then waits for the user or the app. A load that adds nothing isn't repeated. |
| Can it leak an error's text? | The default error row has a fixed text. The error is on `BoundedLoader.Error` for the app. |
| Can sizes from data break it? | Not since this review: an estimate that is zero, negative, infinite or not a number would have broken every position in the list or rendered every item at once. It is replaced by `DefaultSize`, with a test. |

**What is left to the app.** `ItemsPage.TotalCount` comes from the app's server and the list keeps at least 16 bytes for each item
it announces, so a wrong count of a billion uses up the page's memory. Take pages from a server you trust, or check the
count. This affects only the user's own tab.

## The examples site

Its data is made in the page. The source next to each demo comes from files published with the site, whose names are fixed
in the app, and is shown as text. The site runs under a Content Security Policy with Trusted Types, so nothing on it can
set `innerHTML`. It uses `localStorage` for one setting: whether the timing strip is open.

## Building and releasing

Only `NwUi` is a dependency of the package. The workflows have read-only permission except where a release or the example
site is published, and NuGet publishing uses a short-lived token, so no key is stored.
