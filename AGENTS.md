# Working on this repository

NwUi.Contrib.Virtualization renders only the items in view. Its bugs are mostly things that move when they shouldn't, so
every change comes with a test, and coverage never goes down.

## Checks

```sh
dotnet test tests/NetWasm.UI.Contrib.Virtualization.Tests --collect:"XPlat Code Coverage" --results-directory artifacts/coverage
node tools/coverage.mjs artifacts/coverage

dotnet publish samples/Examples -c Release -p:NetWasmOptimization=Oz -o artifacts/Examples
cd tests/e2e && npm install && npx playwright install && cd ../..
node tests/e2e/examples-e2e.mjs artifacts/Examples chromium
```

Repeat the last one with `firefox` and `webkit`. To open the examples site, serve `artifacts/Examples` with any static
file server, or run `node tools/serve.mjs artifacts/Examples`.

## Rules

- **A fix has a test that fails without it.** Movement is tested both in the unit tests, with sizes set by hand, and in
  the browser tests, where the browser lays things out.
- **Coverage stays at or above `coverage.json`**; raise it when coverage rises. [docs/coverage.md](docs/coverage.md)
  explains what isn't covered.
- **Pay to play.** An optional part is a class derived from `GroupFeature`, `PageFeature` or `NearEndFeature`, created
  only in the setter that turns it on, so an app without it doesn't download it. CI checks that, and
  `size-budget.json`, with `samples/SizeProbe`.
- **No work per scroll in proportion to the number of items**, and never quadratic work. Every retry and every correction
  has a limit.
- **No JavaScript in the package**, and only public NetWasm.UI API.
- Left comes before top in every NetWasm.UI scroll call. All are doubles, so a swapped pair compiles:
  `ScrollArgumentTests` uses different numbers for each.
- Public API changes go in `PublicAPI.Unshipped.txt`, user-visible ones in `CHANGELOG.md`,
  `docs/options.md` and `docs/guide.md`. A sample in the documentation needs the same code in a `Docs*` file of the unit
  tests, which check both.
- Comments say why, not what changed.

## Releasing

See [README.md](README.md#releasing).
