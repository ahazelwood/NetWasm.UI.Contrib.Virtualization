// What each part of the package adds to an app: compares the published size probes (samples/SizeProbe, one folder per
// probe) with the one that doesn't use the package, and checks that a part nobody turned on isn't in the app.
//   node tools/probe-sizes.mjs <folder of probe folders> [--budget <file.json>] [--write-budget <file.json>]
import { readdirSync, readFileSync, statSync, writeFileSync, appendFileSync } from "node:fs";
import { extname, join } from "node:path";
import { brotliCompressSync, constants } from "node:zlib";

const args = process.argv.slice(2);
const option = name => (args.includes(name) ? args[args.indexOf(name) + 1] : undefined);
const dir = args[0];
if (!dir) throw new Error("usage: probe-sizes.mjs <folder of probe folders> [--budget file] [--write-budget file]");

// A text only that part's code uses, so finding it means the part is in the app.
const marks = {
  "loading more near the end": "Couldn't load more items.",
  "sticky group headers": "data-pinned-header",
  "the grid": "data-virtual-grid",
  "the masonry": "data-virtual-masonry",
};
const uses = {
  None: [], List: [], ListReactive: [], ListSignal: [], ListPaged: [],
  ListNearEnd: ["loading more near the end"],
  ListGroups: ["sticky group headers"],
  Grid: ["the grid"],
  Masonry: ["the masonry"],
  All: Object.keys(marks),
};

const probes = {};
let failed = false;
for (const name of readdirSync(dir).filter(n => statSync(join(dir, n)).isDirectory())) {
  const total = { raw: 0, brotli: 0, wasmRaw: 0, wasmBrotli: 0 };
  let wasm = Buffer.alloc(0);
  (function walk(d) {
    for (const entry of readdirSync(d)) {
      const path = join(d, entry);
      if (statSync(path).isDirectory()) { walk(path); continue; }
      if (![".wasm", ".mjs", ".js"].includes(extname(entry))) continue;
      const bytes = readFileSync(path);
      const brotli = brotliCompressSync(bytes, { params: { [constants.BROTLI_PARAM_QUALITY]: 11 } }).length;
      total.raw += bytes.length;
      total.brotli += brotli;
      if (entry.endsWith(".wasm")) { wasm = Buffer.concat([wasm, bytes]); total.wasmRaw += bytes.length; total.wasmBrotli += brotli; }
    }
  })(join(dir, name));
  probes[name] = total;
  for (const [part, text] of Object.entries(marks)) {
    const there = wasm.includes(Buffer.from(text, "utf8")) || wasm.includes(Buffer.from(text, "utf16le"));
    const wanted = uses[name]?.includes(part) ?? false;
    if (there !== wanted) {
      failed = true;
      console.log(`FAIL ${name}: ${part} is ${there ? "in the app, though nothing turned it on" : "missing from the app, or its mark is out of date"}`);
    }
  }
}

const base = probes.None;
if (!base) throw new Error("no None probe to compare with");
const signed = n => (n > 0 ? "+" : "") + n.toLocaleString("en-US");
const budget = option("--budget") ? JSON.parse(readFileSync(option("--budget"), "utf8")) : undefined;
const lines = ["| App | Raw | Brotli | Added, raw | Added, Brotli |", "|---|--:|--:|--:|--:|"];
const added = {};
for (const [name, size] of Object.entries(probes).sort((a, b) => a[1].brotli - b[1].brotli)) {
  added[name] = size.brotli - base.brotli;
  lines.push(`| ${name} | ${size.raw.toLocaleString("en-US")} | ${size.brotli.toLocaleString("en-US")} | ${signed(size.raw - base.raw)} | ${signed(added[name])} |`);
  if (budget && name !== "None" && !(added[name] <= budget[name])) {
    failed = true;
    lines.push(`| **${name} adds more than its budget** | | | | ${budget[name]} |`);
  }
}
const table = lines.join("\n");
console.log(table);
if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### What each part adds\n\n${table}\n`);
if (option("--write-budget")) {
  // 3% of room: a compiler update moves sizes a little, a part that comes back moves them much more.
  delete added.None;
  writeFileSync(option("--write-budget"), JSON.stringify(Object.fromEntries(Object.entries(added).map(([k, v]) => [k, Math.ceil(v * 1.03)])), null, 2) + "\n");
}
process.exit(failed ? 1 : 0);
