// Adapted from the NetWasm.UI site (https://github.com/matengo/NetWasm.UI/tree/main/site, MIT).
// [JSImport] module "site.interop" (see SiteJs.cs). Plain values in, plain values out.

export function copyText(text) {
  navigator.clipboard?.writeText(text).catch(() => {});
}

// Promise<string> -> Task<string>. Paths are relative to <base href>.
export async function fetchText(path) {
  const response = await fetch(new URL(path, document.baseURI));
  if (!response.ok) throw new Error(`${response.status} ${response.statusText}`);
  return await response.text();
}

// How much of the window's top a sticky element covers once it sticks, and 0 where the stylesheet doesn't make it stick
// (on a phone).
/** How many rows as high as the highest one in `selector` fit in the tallest element this browser lays out. */
export function mostRows(selector) {
  const probe = document.createElement("div");
  probe.style.cssText = "position:absolute;top:0;width:1px;height:1e9px;visibility:hidden";
  // In a box that clips it, so the page doesn't get that long for a moment.
  const box = document.createElement("div");
  box.style.cssText = "position:absolute;top:0;width:1px;height:1px;overflow:hidden";
  box.append(probe);
  document.body.append(box);
  const tallest = probe.getBoundingClientRect().height;
  box.remove();
  const row = Math.max(1, ...Array.from(document.querySelectorAll(`${selector} article`), e => e.offsetHeight));
  return Math.floor(tallest / row);
}

export function stuckHeight(selector) {
  const element = document.querySelector(selector);
  if (!element) return 0;
  const style = getComputedStyle(element);
  return style.position === "sticky" ? parseFloat(style.top) + element.offsetHeight : 0;
}
