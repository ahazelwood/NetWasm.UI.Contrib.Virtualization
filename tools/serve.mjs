// Serves the published examples site on this machine only, to try it in a browser.
//   node tools/serve.mjs <published app> [port, 5210 by default]
import { createServer } from "node:http";
import { existsSync, readFileSync, statSync } from "node:fs";
import { extname, join, resolve, sep } from "node:path";

const [dir, port = "5210"] = process.argv.slice(2);
if (!dir || !existsSync(join(dir, "index.html"))) {
  console.error("usage: node tools/serve.mjs <published app> [port]");
  process.exit(2);
}
const root = resolve(dir);
const types = {
  ".html": "text/html; charset=utf-8", ".mjs": "text/javascript", ".js": "text/javascript", ".wasm": "application/wasm",
  ".json": "application/json", ".css": "text/css", ".svg": "image/svg+xml", ".txt": "text/plain; charset=utf-8",
};
createServer((request, response) => {
  let path;
  try {
    path = decodeURIComponent(new URL(request.url, "http://localhost").pathname);
  } catch {
    response.writeHead(400).end();
    return;
  }
  const file = resolve(join(root, extname(path) ? path : "index.html"));
  if (!file.startsWith(root + sep) || !existsSync(file) || !statSync(file).isFile()) {
    response.writeHead(404).end();
    return;
  }
  response.writeHead(200, { "content-type": types[extname(file)] ?? "application/octet-stream", "cache-control": "no-store" });
  response.end(readFileSync(file));
}).listen(Number(port), "127.0.0.1", () => console.log(`http://127.0.0.1:${port}/  (Ctrl+C stops it)`));
