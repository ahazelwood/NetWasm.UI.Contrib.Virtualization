# Changelog

All notable changes to NetWasm.UI.Contrib.Virtualization. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [SemVer](https://semver.org/);
before 1.0, a minor version may break the API.

## [Unreleased]

## [0.1.1] - 2026-12-27

No API or behaviour changes; the package's code is the same as 0.1.0. The version now matches the other NwUi.Contrib
packages.

- Packing now compares the API with 0.1.0 and fails on a breaking change.

## [0.1.0] - 2026-12-26

First version, for NetWasm.UI 0.23.0 or later.

- `VirtualList<T>`: items of any size, down or sideways, in a box, in the page or as table rows; paged data, load-more
  with bounded retries, sticky group headers, fast-scroll placeholders, a saved place.
  Pages that leave the view before they have loaded are cancelled.
- `VirtualGrid<T>`: columns that follow the width.
- `VirtualMasonry<T>`: items of different heights in the shortest column. Only the items around the view are placed, so
  scrolling costs the same however many there are.
- What is on screen stays still when items are added, removed or resized (`VirtualAnchorMode`).
- Works with plain items and with reactive ones, whose changes update the page without the list being read again, and with
  lists that change in place and tell their readers.
- The ARIA feed pattern with its keys, and right-to-left placement, also when the page changes direction while it is open.
