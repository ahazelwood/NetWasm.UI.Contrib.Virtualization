// What an inbox costs, kept four ways (samples/InboxBench): plain records or reactive mails, in a plain list or in a
// SignalList. For each way and size it does what a user does (reads, stars, deletes, archives, gets a mail), and prints
// the time of the click handler with everything the update does (not the browser's layout), and how many rows it drew.
// There is no pass or fail on time; it fails when an action doesn't show. About two minutes.
//   node tests/e2e/inbox-speed.mjs [<playwright package folder>] <published app>
import { serve, playwright, origin } from "./site.mjs";

const args = process.argv.slice(2);
const pw = await playwright(args.length > 1 ? args[0] : undefined);
const browser = await pw.chromium.launch();
const actions = ["read", "star", "delete", "archive", "arrive", "read-all"];
let failed = 0;
console.log(`| Kept as | Mails | Open, ms | ${actions.map(a => `${a}, ms (rows drawn)`).join(" | ")} | Memory, MB |`);
console.log(`|---|--:|--:|${actions.map(() => "--:|").join("")}--:|`);
for (const size of [1000, 10000, 50000]) {
  for (const way of ["records", "reactive-items", "signal-list", "signal-list-reactive-items"]) {
    // A page of its own for each line: none starts with what another left in memory.
    const page = await (await browser.newContext({ viewport: { width: 1000, height: 1000 } })).newPage();
    page.on("pageerror", e => { failed++; console.log(`FAIL ${way} ${size}: ${e.message}`); });
    await page.addInitScript(() => {
      const grow = WebAssembly.instantiate;
      globalThis.memories = [];
      const keep = r => { for (const v of Object.values((r.instance ?? r).exports)) if (v instanceof WebAssembly.Memory) memories.push(v); return r; };
      WebAssembly.instantiate = (...a) => grow.apply(WebAssembly, a).then(keep);
      const stream = WebAssembly.instantiateStreaming;
      WebAssembly.instantiateStreaming = (...a) => stream.apply(WebAssembly, a).then(keep);
    });
    await serve(page, args[args.length - 1]);
    await page.goto(origin);
    await page.waitForSelector("#read");
    if (!await page.locator(`#${way}-${size}`).count()) { await page.context().close(); continue; }
    const run = await page.evaluate(async ({ id, actions }) => {
      const $ = s => document.querySelector(s), idle = () => new Promise(r => setTimeout(r, 15));
      const time = s => { const e = $(s), from = performance.now(); e.click(); return performance.now() - from; };
      const text = () => $("[data-virtual-list]").innerHTML.replace(/ data-draw="\d+"/g, "");
      const last = () => Math.max(0, ...[...document.querySelectorAll("[data-draw]")].map(e => +e.dataset.draw));
      const open = time("#" + id);
      await idle();
      $("#middle").click();
      await idle();
      const out = {};
      for (const action of actions) {
        // The first ones warm the code up.
        const times = [], reps = action === "read-all" ? 7 : 25;
        let drawn = 0, shown = true;
        for (let i = 0; i < reps + 5; i++) {
          const before = text(), from = last();
          const ms = time("#" + action);
          // An arriving mail is above the view: what shows must not change, only the space above.
          shown &&= action === "arrive" ? true : text() !== before;
          if (i >= 5) { times.push(ms); drawn = Math.max(drawn, last() - from); }
          await idle();
        }
        times.sort((a, b) => a - b);
        out[action] = { ms: times[times.length >> 1], drawn, shown };
      }
      return { open, out, memory: Math.max(0, ...memories.map(m => m.buffer.byteLength)) / 1048576 };
    }, { id: `${way}-${size}`, actions });
    for (const a of actions) if (!run.out[a].shown) { failed++; console.log(`FAIL ${way} ${size}: ${a} doesn't show`); }
    console.log(`| ${way} | ${size} | ${run.open.toFixed(1)} | ${actions.map(a => `${run.out[a].ms.toFixed(2)} (${run.out[a].drawn})`).join(" | ")} | ${run.memory.toFixed(1)} |`);
    await page.context().close();
  }
}
await browser.close();
process.exitCode = failed ? 1 : 0;
