// Serves the published examples site to a Playwright page from disk, the way GitHub Pages does and with a strict Content
// Security Policy, so the tests need no server and the app is shown to work without unsafe scripts.
import { readFileSync, existsSync, statSync } from "node:fs";
import { join, extname, normalize } from "node:path";
import { pathToFileURL } from "node:url";

const types = {
  ".html": "text/html", ".mjs": "text/javascript", ".js": "text/javascript", ".wasm": "application/wasm",
  ".json": "application/json", ".css": "text/css", ".svg": "image/svg+xml", ".txt": "text/plain",
};
// script-src is the one NetWasm.UI documents: the NetWasm runtime loads part of itself as a module from a blob: URL.
const csp = "default-src 'self'; script-src 'self' 'wasm-unsafe-eval' blob:; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'self'; form-action 'self'";

const origin = "http://app.test";

/** The examples, as the sidebar names them, and their paths. */
export const examples = {
  "Feed": "feed", "Page feed": "page-feed", "Inbox": "inbox", "Chat": "chat", "Contacts": "contacts", "Grid": "grid",
  "Masonry": "masonry", "Carousel": "carousel", "Table": "table", "Paged data": "paged", "Infinite": "infinite",
};

/** Playwright from `dir`, the folder of its npm package (CI installs it here; a local run may name another copy). */
export const playwright = dir => import(dir ? pathToFileURL(join(dir, "index.mjs")).href : "playwright");

/** The path the site in `dir` is served under: "/", or what tools/pages.mjs set. */
export const basePath = dir => /<base href="([^"]*)"/.exec(readFileSync(join(dir, "index.html"), "utf8"))[1];

/** Serves the site in `dir` under its base path. `rtl` makes its page a right-to-left one from the start. */
export async function serve(page, dir, { rtl = false } = {}) {
  const base = basePath(dir);
  await page.route(origin + "/**", route => {
    const path = normalize(new URL(route.request().url()).pathname).replace(/\\/g, "/");
    if (!path.startsWith(base)) return route.fulfill({ status: 404 });
    let name = path.slice(base.length) || "index.html", status = 200;
    // A page of the app: GitHub Pages has no file for it and answers with 404.html, which is the app.
    if (!extname(name)) [name, status] = base === "/" ? ["index.html", 200] : ["404.html", 404];
    const file = join(dir, name);
    if (!existsSync(file) || !statSync(file).isFile()) return route.fulfill({ status: 404 });
    let body = readFileSync(file);
    if (rtl && name.endsWith(".html")) body = body.toString("utf8").replace("<html ", '<html dir="rtl" ');
    return route.fulfill({ status, contentType: types[extname(file)] ?? "application/octet-stream", body, headers: { "content-security-policy": csp } });
  });
}

/** Loads the front page. */
export async function openOverview(page, dir) {
  await page.goto(origin + basePath(dir));
  await page.waitForSelector(".example-card", { timeout: 30000 });
}

/** Loads the page of an example, straight from its address, and waits for its list. */
export async function openDemo(page, dir, title) {
  await page.goto(origin + basePath(dir) + examples[title]);
  await showsDemo(page, title);
}

/** Waits until the example is on the page with its first items. */
export const showsDemo = (page, title) => page.waitForFunction(slug =>
  document.querySelector(`[data-example="${slug}"]`)?.querySelector("[data-virtual-list], [data-virtual-masonry]")?.querySelector("[data-index]"),
  examples[title], { timeout: 30000 });
