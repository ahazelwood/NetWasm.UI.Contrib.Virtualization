// The example app in one browser: every demo renders and scrolls, what is on screen stays where it is while items come
// and go (all layouts, after a jump and without one), keys, focus, right-to-left, narrow windows, and axe. Most of the
// time is waiting for a list to settle, so the parts run three at a time, each on a page of its own.
//   node tests/e2e/feed-e2e.mjs [<playwright package folder>] <published app> <chromium|firefox|webkit> [<axe.min.js>] [--start-only] [--only=<text>]
// --start-only stops after checking that the app starts. --only runs the parts whose name has that text, one at a time.
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { check, finish } from "./check.mjs";
import { serve, openDemo, playwright } from "./site.mjs";

const startOnly = process.argv.includes("--start-only");
const only = process.argv.find(a => a.startsWith("--only="))?.slice("--only=".length);
const args = process.argv.slice(2).filter(a => !a.startsWith("--"));
const at = args.findIndex(a => ["chromium", "firefox", "webkit"].includes(a));
if (at < 1) throw new Error("usage: feed-e2e.mjs [<playwright folder>] <published app> <browser> [<axe.min.js>]");
const [app, name] = [args[at - 1], args[at]];
const pw = await playwright(at > 1 ? args[0] : undefined);
const axe = readFileSync(args[at + 1] ?? createRequire(import.meta.url).resolve("axe-core/axe.min.js"), "utf8");
const browser = await pw[name].launch();
const errors = [];

// How far, in pixels, an item may end from where it was: a browser rounds scroll positions to device pixels.
const slack = 1.5;

async function newPage(options = {}, width = 1440, height = 1000) {
  const context = await browser.newContext({ viewport: { width, height } });
  const page = await context.newPage();
  // Not an error: WebKit says so when rows that came into view while others were measured wait for the next frame.
  const report = text => { if (!/ResizeObserver loop completed|404|Failed to load resource/.test(text)) errors.push(text); };
  page.on("pageerror", e => report(String(e)));
  page.on("console", m => { if (m.type() === "error") report(m.text()); });
  await page.addInitScript(() => {
    const scroller = () => document.querySelector("[data-virtual-list], [data-virtual-masonry]");
    // By display: flex-direction is "row" on every element that isn't a flex box, too.
    const horizontal = s => getComputedStyle(s).display === "flex" && s.hasAttribute("data-virtual-list");
    const inPage = s => getComputedStyle(s).overflowY === "visible";
    const items = s => [...s.querySelectorAll("article[data-index], tr[data-index]")].filter(e => !e.style.clipPath);
    const id = e => /#\d+/.exec(e.textContent)?.[0] ?? e.textContent;
    // Where an item is from the view's start, in the direction the list scrolls.
    const place = e => {
      const s = scroller(), r = e.getBoundingClientRect();
      if (inPage(s)) return r.top;
      const v = s.getBoundingClientRect();
      if (!horizontal(s)) return r.top - v.top;
      return getComputedStyle(s).direction === "rtl" ? v.right - r.right : r.left - v.left;
    };
    const size = e => { const r = e.getBoundingClientRect(); return horizontal(scroller()) ? r.width : r.height; };
    let watched = [], worst, watching = false, lost = null;
    const find = w => w.element.isConnected ? w.element : items(scroller()).find(e => id(e) === w.id);
    // How far the item is from where it was: of several, the one that moved most. Null when one is no longer rendered.
    const off = () => {
      let most = 0;
      for (const w of watched) {
        const e = find(w);
        if (!e) return null;
        const by = place(e) - w.was;
        if (Math.abs(by) > Math.abs(most)) most = by;
      }
      return most;
    };
    const focusShows = () => {
      const e = document.activeElement?.closest("article");
      if (!e) return true;
      const s = scroller(), r = e.getBoundingClientRect();
      const v = inPage(s) ? { top: 0, bottom: innerHeight } : s.getBoundingClientRect();
      return r.bottom > v.top && r.top < v.bottom;
    };
    globalThis.t = {
      scroller, place, items, id, focusShows,
      // From now on, notes each painted frame in which the article that has focus is out of view.
      followFocus() { this.mark(); lost = []; },
      lostFocus() { const all = lost; lost = null; return all; },
      // The item being read: across the view's start. In a masonry every tile on screen: its lanes stay level.
      mark() {
        const s = scroller();
        const shown = items(s).filter(e => place(e) + size(e) > 1);
        const read = s.hasAttribute("data-virtual-masonry")
          ? shown.filter(e => place(e) < s.clientHeight)
          : [shown.reduce((a, b) => place(b) < place(a) - 1 ? b : a)];
        watched = read.map(element => ({ element, id: id(element), was: place(element) }));
        worst = 0;
        if (!watching) {
          watching = true;
          // What is painted, which is what a user sees: before that, rows just added are at their real sizes and the
          // list hasn't been told them yet (a resize observer tells it, between layout and paint). So this is read by a
          // resize observer made after the list's, which runs after it, in every frame: its element changes size in
          // each. A task posted from the frame can run late, when a click has already changed the page again. The
          // element is deeper than any row, as rows are only measured again in a frame when they are deeper than all
          // that was.
          let probe = document.body;
          for (let depth = 0; depth < 40; depth++) probe = probe.appendChild(document.createElement("div"));
          probe.style.cssText = "position:fixed;top:0;left:0;height:0;width:1px";
          new ResizeObserver(() => {
            worst = Math.max(worst, Math.abs(off() ?? 0));
            if (lost && !focusShows()) lost.push(document.activeElement.closest("article").dataset.index);
          }).observe(probe);
          const frame = () => {
            probe.style.width = probe.style.width === "1px" ? "2px" : "1px";
            requestAnimationFrame(frame);
          };
          requestAnimationFrame(frame);
        }
        return watched[0].id;
      },
      moved() { const by = off(); return by === null ? null : { by, worst }; },
      position() {
        const s = scroller();
        return inPage(s) ? scrollY : horizontal(s) ? s.scrollLeft : s.scrollTop;
      },
      toEnd() {
        const s = scroller();
        return inPage(s) ? s.getBoundingClientRect().bottom - innerHeight
          : horizontal(s) ? s.scrollWidth - s.clientWidth - Math.abs(s.scrollLeft) : s.scrollHeight - s.clientHeight - s.scrollTop;
      },
    };
  });
  await serve(page, app, options);
  return page;
}

// Until the list has stopped moving and growing: the same for 0.6 s (pictures arrive for up to 1.3 s after a card
// renders, so their wait comes first), and never more than 8 s.
async function settle(page, first = 1300) {
  await page.waitForTimeout(first);
  let last = "", same = 0;
  for (let i = 0; i < 65 && same < 6; i++) {
    const now = await page.evaluate(() => {
      const s = t.scroller();
      return [t.position(), s.scrollHeight, s.scrollWidth, s.querySelectorAll("*").length].join();
    });
    same = now === last ? same + 1 : 0;
    last = now;
    await page.waitForTimeout(100);
  }
}

const button = (page, text) => page.locator("main").getByRole("button", { name: text, exact: true });

async function wheel(page, down, right = 0) {
  const box = await page.evaluate(() => {
    const r = t.scroller().getBoundingClientRect();
    return { x: r.left + r.width / 2, y: Math.min(innerHeight - 60, Math.max(r.top + 40, (Math.max(0, r.top) + Math.min(innerHeight, r.bottom)) / 2)) };
  });
  await page.mouse.move(box.x, box.y);
  for (let i = 0; i < 5; i++) {
    await page.mouse.wheel(right / 5, down / 5);
    await page.waitForTimeout(40);
  }
}

async function stays(page, what, action) {
  await action();
  await settle(page);
  const moved = await page.evaluate(() => t.moved());
  check(`${name}: ${what}`, moved !== null && Math.abs(moved.by) <= slack,
    moved ? `moved ${moved.by.toFixed(1)}px (at worst ${moved.worst.toFixed(1)}px)` : "the item is no longer rendered");
  return moved;
}

// ---- What is on screen stays, in every layout

const layouts = [
  { demo: "Feed", add: ["Prepend", "Append"], jump: true },
  { demo: "Page feed", add: ["Prepend", "Append"], jump: true },
  { demo: "Table", add: ["Prepend 10", "Append 10"], jumpButton: "Row 50,000" },
  { demo: "Grid", add: ["Prepend", "Append"], jump: true },
  { demo: "Masonry", add: ["Prepend", "Append"], jump: true },
  { demo: "Carousel", add: ["Prepend", "Append"], jump: true, sideways: true },
  { demo: "Contacts", add: ["Prepend", "Append"], jumpButton: "M" },
];

async function holdsStill(page, { demo, add: [prepend, append], jump, jumpButton, sideways }, rtl = "") {
  const label = demo + rtl;
  await openDemo(page, demo);
  await wheel(page, sideways ? 0 : 3000, sideways ? (rtl ? -3000 : 3000) : 0);
  await settle(page);
  check(`${name}: ${label} scrolls with the wheel`, Math.abs(await page.evaluate(() => t.position())) > 500);

  await page.evaluate(() => t.mark());
  let worst = 0;
  for (const [i, text] of [append, append, append, prepend, prepend].entries()) {
    const moved = await stays(page, `${label}: ${text} (${i + 1} of 5 after scrolling) keeps the item read in place`, () => button(page, text).click());
    worst = Math.max(worst, moved?.worst ?? 0);
  }

  await button(page, jumpButton ?? "Go").first().click();
  await settle(page);
  await page.evaluate(() => t.mark());
  for (const [i, text] of [append, append, prepend].entries()) {
    const moved = await stays(page, `${label}: ${text} (${i + 1} of 3 after a jump) keeps the item read in place`, () => button(page, text).click());
    worst = Math.max(worst, moved?.worst ?? 0);
  }

  // Not only at the end: no frame in between may show it elsewhere.
  check(`${name}: ${label}: it never moved in between either`, worst <= 2, `${worst.toFixed(1)}px in some frame`);
}

async function edges(page, { demo, add: [prepend, append], sideways }) {
  // At the very top, reading there: what is there stays, and the new items are above it.
  await openDemo(page, demo);
  await settle(page);
  await page.evaluate(() => t.mark());
  await stays(page, `${demo}: ${prepend} at the very start keeps the first item in place`, () => button(page, prepend).click());

  // Held at the start: the new items come into view.
  await openDemo(page, demo);
  await page.locator("main [data-hold]").selectOption("Start");
  await settle(page);
  const before = await page.evaluate(() => t.position());
  await button(page, prepend).click();
  await settle(page);
  const after = await page.evaluate(() => t.position());
  check(`${name}: ${demo}: held at the start, ${prepend} shows the new items`, Math.abs(after - before) <= slack, `${before} to ${after}`);

  // Held at the end.
  await page.locator("main [data-hold]").selectOption("End");
  await page.evaluate(() => {
    const s = t.scroller();
    s.dispatchEvent(new WheelEvent("wheel", { bubbles: true }));
    if (getComputedStyle(s).overflowY === "visible") scrollTo(0, scrollY + s.getBoundingClientRect().bottom - innerHeight);
    else s.scrollTo({ top: s.scrollHeight, left: s.scrollWidth });
  });
  await settle(page);
  await button(page, append).click();
  await settle(page);
  const left = await page.evaluate(() => t.toEnd());
  check(`${name}: ${demo}: held at the end, ${append} stays at the end`, Math.abs(left) <= 2, `${left.toFixed(1)}px from it`);
}

// The parts: independent of each other, so one that throws is one failed check and the others still report.
const jobs = [];
const job = (label, run, options) => { if (!only || label.includes(only)) jobs.push({ label, run, options }); };
for (const layout of layouts) {
  job(`${layout.demo}: what is on screen stays`, page => holdsStill(page, layout));
  job(`${layout.demo}: at the edges`, page => edges(page, layout));
}

job("The frame check itself: one wrong frame is seen", async page => {
  await openDemo(page, "Feed");
  await settle(page);
  await page.evaluate(() => t.mark());
  await page.waitForTimeout(200);
  const before = (await page.evaluate(() => t.moved())).worst;
  await page.evaluate(() => new Promise(done => {
    const row = t.items(t.scroller()).find(e => t.place(e) + e.offsetHeight > 1);
    requestAnimationFrame(() => {
      row.style.translate = "0 30px";
      requestAnimationFrame(() => { row.style.translate = ""; requestAnimationFrame(done); });
    });
  }));
  const after = (await page.evaluate(() => t.moved())).worst;
  check(`${name}: the frame check sees an item that is off for one frame`, before < 1 && Math.abs(after - 30) < 1, `${before}, then ${after}`);
});

// ---- The other demos

job("Paged data", async page => {
  await openDemo(page, "Paged data");
  await page.locator("main select").nth(1).selectOption("0");
  await button(page, "Go").click();
  await page.waitForFunction(() => t.items(t.scroller()).some(e => e.dataset.index === "50000" && /#\d+/.test(e.textContent)), null, { timeout: 10000 });
  await settle(page);
  await page.evaluate(() => t.mark());
  await stays(page, "Paged data: Refresh after rows were added at the top finds the row read again", () =>
    button(page, "Server adds 5 at the top + Refresh").click());
});

job("Infinite", async page => {
  await openDemo(page, "Infinite");
  const posts = () => page.locator("#hud").textContent().then(s => Number(/^(\d+) of/.exec(s)[1]));
  await button(page, "To the end").click();
  await page.waitForFunction(() => parseInt(document.querySelector("#hud").textContent) > 30, null, { timeout: 8000 });
  await page.locator("main input[type=checkbox]").check();
  await button(page, "To the end").click();
  await page.waitForSelector("[data-load-error]", { timeout: 15000 });
  const failedAt = await posts();
  await page.locator("main input[type=checkbox]").uncheck();
  await page.locator("[data-load-error] button").click();
  await page.waitForFunction(n => parseInt(document.querySelector("#hud").textContent) > n, failedAt, { timeout: 8000 });
  check(`${name}: Infinite: loads more, stops at a failing server, and Retry goes on`, await posts() > failedAt);
});

job("Chat", async page => {
  await openDemo(page, "Chat");
  await settle(page);
  check(`${name}: Chat opens at the latest message`, Math.abs(await page.evaluate(() => t.toEnd())) <= 2);
  await button(page, "3 arrive now").click();
  await settle(page);
  check(`${name}: Chat follows new messages`, Math.abs(await page.evaluate(() => t.toEnd())) <= 2);
  await wheel(page, -1500);
  await settle(page);
  await page.evaluate(() => t.mark());
  await stays(page, "Chat: messages arriving while reading back leave the view alone", () => button(page, "3 arrive now").click());
  await page.evaluate(() => { const s = t.scroller(); s.dispatchEvent(new WheelEvent("wheel")); s.scrollTop = 0; });
  await settle(page);
  await page.evaluate(() => t.mark());
  await stays(page, "Chat: older messages loaded above leave the view alone", () => button(page, "Load 50 older messages").click());
});

// ---- Keys and focus

const focused = page => page.evaluate(() => {
  const e = document.activeElement?.closest("article");
  if (!e) return null;
  return { id: t.id(e), index: Number(e.dataset.index), inView: t.focusShows() };
});
// A row that isn't rendered yet takes focus once it is: waits for that, 3 s at most; the check after it decides.
const focusReaches = (page, index) =>
  page.waitForFunction(i => document.activeElement?.closest("article")?.dataset.index === String(i), index, { timeout: 3000 }).catch(() => {});
for (const demo of ["Feed", "Page feed", "Grid", "Masonry", "Contacts"]) job(`${demo}: keys and focus`, async page => {
  await openDemo(page, demo);
  await settle(page);
  await page.evaluate(() => t.items(t.scroller())[0].focus());
  const from = (await focused(page)).index;
  await page.evaluate(() => t.followFocus());
  for (let i = 0; i < 12; i++) await page.keyboard.press("PageDown");
  await focusReaches(page, from + 12);

  // The pictures of the articles above arrive after it has focus: it is still in view then, and in every frame on the way.
  await settle(page);
  const lost = await page.evaluate(() => t.lostFocus());
  check(`${name}: ${demo}: Page Down never paints the focused article out of view`, lost.length === 0, JSON.stringify(lost));
  let now = await focused(page);
  check(`${name}: ${demo}: Page Down moves to the next article each time, in view`, now?.index === from + 12 && now.inView, JSON.stringify(now));
  await page.keyboard.press("PageUp");
  await focusReaches(page, from + 11);
  now = await focused(page);
  check(`${name}: ${demo}: Page Up goes back`, now?.index === from + 11 && now.inView, JSON.stringify(now));

  // Added without a click, which would take the focus.
  await settle(page);
  await page.evaluate(() => { t.mark(); [...document.querySelectorAll("main button")].find(b => b.textContent === "Prepend").click(); });
  await settle(page);
  const later = await focused(page);
  check(`${name}: ${demo}: Prepend leaves focus on the same article`, later?.id === now.id && later.index > now.index, JSON.stringify([now, later]));
  const moved = await page.evaluate(() => t.moved());
  check(`${name}: ${demo}: and the view where it was`, moved && Math.abs(moved.by) <= slack, JSON.stringify(moved));
});

// ---- Accessibility and narrow windows

async function audit(p, label) {
  // evaluate isn't subject to the page's CSP, so the app keeps its strict one.
  await p.evaluate(axe);
  const found = await p.evaluate(() => globalThis.axe.run(document, { resultTypes: ["violations"] })
    .then(r => r.violations.map(v => `${v.id} (${v.impact}): ${v.nodes.slice(0, 3).map(n => n.target.join(" ")).join(", ")}`)));
  check(`${name}: ${label}: no accessibility violations`, found.length === 0, found.join("; "));
}
const all = ["Feed", "Page feed", "Paged data", "Infinite", "Table", "Chat", "Grid", "Masonry", "Carousel", "Contacts"];
for (const demo of all) {
  job(`${demo}: accessibility`, async page => {
    await openDemo(page, demo);
    await settle(page, 1500);
    await audit(page, demo);
  });
}
for (const [width, height] of [[1100, 800], [820, 1000], [375, 760]]) job(`at ${width}px`, async page => {
  await page.setViewportSize({ width, height });
  for (const demo of all) {
    await openDemo(page, demo);
    await page.waitForTimeout(200);
    const over = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth);
    check(`${name}: ${demo} at ${width}px: the page doesn't scroll sideways`, over <= 0, `${over}px too wide`);
  }
});

// ---- Right to left

job("Carousel, right to left", async rtl => {
  await holdsStill(rtl, layouts.find(l => l.demo === "Carousel"), " (right to left)");
  await openDemo(rtl, "Carousel");
  const start = await rtl.evaluate(() => {
    const s = t.scroller().getBoundingClientRect(), r = t.items(t.scroller())[0].getBoundingClientRect();
    return s.right - r.right;
  });
  check(`${name}: right to left, the carousel starts at the right edge`, start >= 0 && start < 20, `${start}px from it`);
}, { rtl: true });
job("Masonry, right to left", async rtl => {
  await holdsStill(rtl, layouts.find(l => l.demo === "Masonry"), " (right to left)");
  const lanes = await rtl.evaluate(() => {
    const x = lane => t.scroller().querySelector(`[data-lane="${lane}"]`).getBoundingClientRect().left;
    return [x(0), x(1)];
  });
  check(`${name}: right to left, masonry lanes run from the right`, lanes[0] > lanes[1], lanes.join(", "));
  await audit(rtl, "Masonry (right to left)");
}, { rtl: true });

// ---- Run them

// An app that doesn't start would fail every part, each after its full wait: one page finds out first.
async function starts() {
  const page = await newPage();
  try {
    await openDemo(page, "Feed");
    check(`${name}: the app starts`, true);
    return true;
  } catch (e) {
    check(`${name}: the app starts`, false, [String(e).split("\n")[0], ...errors.slice(0, 3)].join(" | "));
    return false;
  } finally {
    await page.context().close();
  }
}

async function worker() {
  for (let next = jobs.shift(); next; next = jobs.shift()) {
    const page = await newPage(next.options);
    try {
      await next.run(page);
    } catch (e) {
      check(`${name}: ${next.label}: ran to its end`, false, String(e).split("\n")[0]);
    }
    await page.context().close();
  }
}
if (await starts() && !startOnly) {
  if (jobs.length === 0) check(`${name}: a part is named ${only}`, false);
  await Promise.all(only ? [worker()] : [worker(), worker(), worker()]);
}

check(`${name}: no errors in the console`, errors.length === 0, errors.slice(0, 5).join(" | "));
await browser.close();
finish();
