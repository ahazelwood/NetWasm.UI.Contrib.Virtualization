// Pictures of the examples site at four window widths, for a look at a change before it is published.
//   node tests/e2e/screenshots.mjs [<playwright package folder>] <published app> <output folder> [<address of a site to compare with> <a page of it>]
import { mkdirSync } from "node:fs";
import { join } from "node:path";
import { serve, openDemo, openOverview, examples, playwright } from "./site.mjs";

const args = process.argv.slice(2);
const pw = await playwright(args[0].includes("playwright") ? args.shift() : undefined);
const [app, out, compare, comparePage] = args;
mkdirSync(out, { recursive: true });
const browser = await pw.chromium.launch();
const sizes = [[375, 812], [768, 1024], [1280, 800], [1920, 1080]];
// The page feed is 10,000 posts long: only its window.
const shot = (page, name, fullPage = true) => page.screenshot({ path: join(out, `${name}.png`), fullPage });

await Promise.all(sizes.map(async ([width, height]) => {
  const page = await (await browser.newContext({ viewport: { width, height } })).newPage();
  if (compare) {
    for (const [name, path] of [["overview", ""], ["example", comparePage]]) {
      await page.goto(compare + path);
      await page.waitForSelector("h1");
      await page.waitForTimeout(1500);
      await shot(page, `compare-${name}-${width}`);
    }
  }
  await serve(page, app);
  await openOverview(page, app);
  await shot(page, `overview-${width}`);
  for (const [title, slug] of Object.entries(examples)) {
    await openDemo(page, app, title);
    await page.waitForTimeout(2000);
    await shot(page, `${slug}-${width}`, false);
    if (title !== "Page feed") await shot(page, `${slug}-${width}-full`);
  }
}));
await browser.close();
