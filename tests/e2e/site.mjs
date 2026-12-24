// Serves the published example app to a Playwright page from disk, with a strict Content Security Policy, so the tests
// need no server and the app is shown to work without unsafe scripts.
import { readFileSync, existsSync, statSync } from "node:fs";
import { join, extname, normalize } from "node:path";
import { pathToFileURL } from "node:url";

const types = {
  ".html": "text/html", ".mjs": "text/javascript", ".js": "text/javascript", ".wasm": "application/wasm",
  ".json": "application/json", ".css": "text/css", ".svg": "image/svg+xml", ".txt": "text/plain",
};
// script-src is the one NetWasm.UI documents: the NetWasm runtime loads part of itself as a module from a blob: URL.
const csp = "default-src 'self'; script-src 'self' 'wasm-unsafe-eval' blob:; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'self'";

export const origin = "http://app.test/";

/** Playwright from `dir`, the folder of its npm package (CI installs it here; a local run may name another copy). */
export const playwright = dir => import(dir ? pathToFileURL(join(dir, "index.mjs")).href : "playwright");

/** Serves the app in `dir`. `rtl` makes its page a right-to-left one from the start. */
export async function serve(page, dir, { rtl = false } = {}) {
  await page.route(origin + "**", route => {
    const path = normalize(new URL(route.request().url()).pathname);
    const file = join(dir, extname(path) ? path : "index.html");
    if (!existsSync(file) || !statSync(file).isFile()) return route.fulfill({ status: 404 });
    let body = readFileSync(file);
    if (rtl && file.endsWith("index.html")) body = body.toString("utf8").replace("<html ", '<html dir="rtl" ');
    return route.fulfill({ status: 200, contentType: types[extname(file)] ?? "application/octet-stream", body, headers: { "content-security-policy": csp } });
  });
}

/** Opens the app on one of its demos and waits for its list. */
export async function openDemo(page, title) {
  await page.goto(origin);
  await page.waitForSelector("[data-virtual-list]", { timeout: 30000 });
  if (title !== "Feed") {
    // Narrow windows have a menu in place of the tabs.
    const menu = page.locator(".tab-menu");
    if (await menu.isVisible()) await menu.selectOption({ label: title });
    else await page.getByRole("button", { name: title, exact: true }).first().click();
  }
  await page.waitForFunction(t => document.querySelector(".tab.on")?.textContent === t
    && document.querySelector("[data-virtual-list], [data-virtual-masonry]")?.querySelector("[data-index]"), title, { timeout: 30000 });
}
