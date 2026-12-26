// What scrolling costs in Chromium: the same steady wheel scrolling over each layout, and how long the browser spent on
// it (script, layout, everything) per wheel step, with the frame times. Prints a table; there is no pass or fail, as the
// numbers depend on the machine. About two minutes.
//   node tests/e2e/scroll-speed.mjs [<playwright package folder>] <published app>
import { serve, openDemo, playwright } from "./site.mjs";

const args = process.argv.slice(2);
const pw = await playwright(args.length > 1 ? args[0] : undefined);
const browser = await pw.chromium.launch();
const steps = 120, rounds = 3;
const at = (sorted, p) => sorted[Math.min(sorted.length - 1, Math.floor(p * sorted.length))];
console.log("| Demo | Items | Rows shown | Script ms/step | Layout ms/step | All work ms/step | Frame median | p95 | worst |");
console.log("|---|--:|--:|--:|--:|--:|--:|--:|--:|");
for (const [demo, items] of [["Feed", 10000], ["Page feed", 10000], ["Table", 100000], ["Grid", 20000], ["Masonry", 5000], ["Masonry", 50000], ["Carousel", 10000], ["Contacts", 5026]]) {
  const page = await (await browser.newContext({ viewport: { width: 1280, height: 900 } })).newPage();
  await serve(page, args[args.length - 1]);
  await openDemo(page, args[args.length - 1], demo);
  if (items === 50000) {
    // The demo has 5,000: add the rest at the end.
    await page.getByLabel("Batch").fill("5000");
    for (let i = 0; i < 9; i++) await page.getByRole("button", { name: "Append", exact: true }).click();
  }
  await page.waitForTimeout(1500);
  const cdp = await page.context().newCDPSession(page);
  await cdp.send("Performance.enable");
  const metrics = async () => Object.fromEntries((await cdp.send("Performance.getMetrics")).metrics.map(m => [m.name, m.value]));
  const box = await page.evaluate(() => {
    const r = document.querySelector("[data-virtual-list], [data-virtual-masonry]").getBoundingClientRect();
    return { x: r.left + r.width / 2, y: Math.min(innerHeight - 60, Math.max(0, r.top) + 150) };
  });
  await page.mouse.move(box.x, box.y);
  const sideways = demo === "Carousel";
  const runs = [];
  for (let round = 0; round < rounds; round++) {
    await page.evaluate(() => {
      globalThis.frames_ = [];
      let last = 0;
      const frame = now => { if (last) frames_.push(now - last); last = now; globalThis.raf_ = requestAnimationFrame(frame); };
      globalThis.raf_ = requestAnimationFrame(frame);
    });
    const a = await metrics();
    for (let i = 0; i < steps; i++) {
      await page.mouse.wheel(sideways ? 120 : 0, sideways ? 0 : 120);
      await page.waitForTimeout(16);
    }
    const b = await metrics();
    const frames = await page.evaluate(() => { cancelAnimationFrame(raf_); return frames_; });
    const per = key => (b[key] - a[key]) * 1000 / steps;
    frames.sort((x, y) => x - y);
    runs.push({ script: per("ScriptDuration"), layout: per("LayoutDuration"), task: per("TaskDuration"), mid: at(frames, .5), p95: at(frames, .95), max: frames.at(-1) });
  }
  // The median round, by all work.
  const run = runs.sort((x, y) => x.task - y.task)[rounds >> 1];
  const rows = await page.evaluate(() => document.querySelectorAll("article[data-index], tr[data-index]").length);
  const f = v => v.toFixed(2);
  console.log(`| ${demo} | ${items} | ${rows} | ${f(run.script)} | ${f(run.layout)} | ${f(run.task)} | ${f(run.mid)} | ${f(run.p95)} | ${f(run.max)} |`);
  await page.context().close();
}
await browser.close();
