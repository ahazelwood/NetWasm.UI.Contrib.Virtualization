# Working on this repository

NwUi.Contrib.Virtual renders only the items in view. Its bugs are mostly things that move when they shouldn't, so every
change comes with a test, and coverage never goes down.

## Checks

```sh
dotnet test tests/NetWasm.UI.Contrib.Virtual.Tests --collect:"XPlat Code Coverage" --results-directory artifacts/coverage
node tools/coverage.mjs artifacts/coverage

dotnet publish samples/VirtualFeed -c Release -p:NetWasmOptimization=Oz -o artifacts/VirtualFeed
cd tests/e2e && npm install && npx playwright install && cd ../..
node tests/e2e/feed-e2e.mjs artifacts/VirtualFeed chromium
```

Repeat the last one with `firefox` and `webkit`. To open the example app, serve `artifacts/VirtualFeed` with any static
file server, or run `node tools/serve.mjs artifacts/VirtualFeed`.

## Rules

- **A fix has a test that fails without it.** Movement is tested both in the unit tests, with sizes set by hand, and in
  the browser tests, where the browser lays things out.
- **Coverage stays at or above `coverage.json`**; raise it when coverage rises. [docs/coverage.md](docs/coverage.md)
  explains what isn't covered.
- **Pay to play.** An optional part is a class derived from `GroupFeature`, `PageFeature` or `NearEndFeature`, created
  only in the setter that turns it on, so an app without it doesn't download it. CI checks that, and
  `size-budget.json`, with `samples/SizeProbe`.
- **No work per scroll in proportion to the number of items.** Every retry and every correction has a limit. One known
  exception: a masonry places all its items again when new tiles report their sizes ([docs/speed.md](docs/speed.md)).
- **No JavaScript in the package**, and only public NetWasm.UI API.
- Left comes before top in every NetWasm.UI scroll call. All are doubles, so a swapped pair compiles:
  `ScrollArgumentTests` uses different numbers for each.
- Public API changes go in `PublicAPI.Unshipped.txt`, user-visible ones in `CHANGELOG.md` and `docs/guide.md`.
- Comments say why, not what changed.

## Releasing

Set `VersionPrefix` in `Directory.Build.props`, move the changelog's Unreleased section under the version, and push the
tag (`v0.1.0`). `release.yml` runs every check, publishes to NuGet and creates the GitHub release. After the first
release, set `PackageValidationBaselineVersion` in the project so a breaking change fails the build.
