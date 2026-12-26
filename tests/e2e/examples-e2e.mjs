// The examples site in one browser, served as GitHub Pages does: every demo renders and scrolls, what is on screen stays where it is while items come
// and go (all layouts, after a jump and without one), keys, focus, right-to-left, narrow windows, and axe. Most of the
// time is waiting for a list to settle, so the parts run three at a time, each on a page of its own.
//   node tests/e2e/examples-e2e.mjs [<playwright package folder>] <published app> <chromium|firefox|webkit> [<axe.min.js>] [--start-only] [--only=<text>]
// --start-only stops after checking that the app starts. --only runs the parts whose name has that text, one at a time.
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { check, finish } from "./check.mjs";
import { serve, openDemo as open, openOverview, showsDemo, examples, playwright } from "./site.mjs";

const startOnly = process.argv.includes("--start-only");
const only = process.argv.find(a => a.startsWith("--only="))?.slice("--only=".length);
const args = process.argv.slice(2).filter(a => !a.startsWith("--"));
const at = args.findIndex(a => ["chromium", "firefox", "webkit"].includes(a));
if (at < 1) throw new Error("usage: examples-e2e.mjs [<playwright folder>] <published app> <browser> [<axe.min.js>]");
const [app, name] = [args[at - 1], args[at]];
const pw = await playwright(at > 1 ? args[0] : undefined);
const axe = readFileSync(args[at + 1] ?? createRequire(import.meta.url).resolve("axe-core/axe.min.js"), "utf8");
const openDemo = (page, demo) => open(page, app, demo);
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
  { demo: "Inbox", add: ["New mail", "Append"], jump: true },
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

// Whether the view gets to an edge within 60 frames, by off(), a function of the page that says how far it still is
// ("" when it is there). Frames, not a time limit: a busy machine draws them late, and the list can't be faster than
// they are. Says how far it was, and when, for the message of a check that fails.
const arrives = (page, off) => page.evaluate(`(async () => {
  const off = ${off}, start = performance.now(), seen = [];
  for (let frame = 0; frame < 60; frame++) {
    const left = off();
    if (left === "") return { there: true, seen: "" };
    if (frame < 5 || frame % 10 === 0) seen.push(left + " at frame " + frame + ", " + Math.round(performance.now() - start) + "ms");
    await new Promise(requestAnimationFrame);
  }
  return { there: false, seen: seen.join("; ") };
})()`);

async function edges(page, { demo, add: [prepend, append], sideways }) {
  // At the very top, reading there: what is there stays, and the new items are above it.
  await openDemo(page, demo);
  await settle(page);
  await page.evaluate(() => t.mark());
  await stays(page, `${demo}: ${prepend} at the very start keeps the first item in place`, () => button(page, prepend).click());

  // Held at the start, picked in the middle of the list: the view goes there at once, and the new items come into view.
  await openDemo(page, demo);
  await wheel(page, sideways ? 0 : 3000, sideways ? 3000 : 0);
  await settle(page);
  await page.locator("main [data-hold]").selectOption("Start");
  const firstShows = () => arrives(page, () => {
    const first = t.items(t.scroller()).find(e => Number(e.dataset.index) <= 1);
    const covered = document.querySelector(".controls.sticky")?.getBoundingClientRect().bottom ?? 0;
    if (!first) return "no first item";
    const from = t.place(first) - covered;
    return from > -2 && from < innerHeight / 2 ? "" : `${from.toFixed(1)}px`;
  });
  let reached = await firstShows();
  check(`${name}: ${demo}: picking the start goes there at once`, reached.there, reached.seen);
  await settle(page);
  reached = await firstShows();
  check(`${name}: ${demo}: and stays there`, reached.there, reached.seen);
  const before = await page.evaluate(() => t.position());
  await button(page, prepend).click();
  await settle(page);
  const after = await page.evaluate(() => t.position());
  check(`${name}: ${demo}: held at the start, ${prepend} shows the new items`, Math.abs(after - before) <= slack && (await firstShows()).there, `${before} to ${after}`);

  // Held at the end, picked in the middle again.
  await wheel(page, sideways ? 0 : 3000, sideways ? 3000 : 0);
  await settle(page);
  await page.locator("main [data-hold]").selectOption("End");
  const atEnd = () => arrives(page, () => Math.abs(t.toEnd()) <= 2 ? "" : `${t.toEnd().toFixed(1)}px`);
  reached = await atEnd();
  check(`${name}: ${demo}: picking the end goes there at once`, reached.there, reached.seen);
  await settle(page);
  reached = await atEnd();
  check(`${name}: ${demo}: and stays there too`, reached.there, reached.seen);
  for (const time of ["", " again"]) {
    await button(page, append).click();
    await settle(page);
    const left = await page.evaluate(() => t.toEnd());
    check(`${name}: ${demo}: held at the end, ${append}${time} stays at the end`, Math.abs(left) <= 2, `${left.toFixed(1)}px from it`);
  }
}

// After items came in at both ends, "Go" takes the index an item has now, which the item also shows.
async function goes(page, { demo, add: [prepend, append], sideways }) {
  await openDemo(page, demo);
  await settle(page);
  for (const index of [1200, 7, 3001, 1]) {
    await button(page, append).click();
    await button(page, prepend).click();
    await page.getByLabel("Go to index").fill(String(index));
    await button(page, "Go").click();
    await settle(page);
    const at = await page.evaluate(([i, sideways]) => {
      const covered = document.querySelector(".controls.sticky")?.getBoundingClientRect().bottom ?? 0;
      const e = t.items(t.scroller()).find(e => e.dataset.index === String(i));
      if (!e) return null;
      // The carousel puts the card in the middle, or as near to it as its left end allows; the others put the item first.
      const s = t.scroller(), middle = s.clientWidth / 2 - e.offsetWidth / 2, place = t.place(e);
      const wanted = !sideways ? covered : s.scrollLeft === 0 ? Math.min(place, middle) : middle;
      return { from: place - wanted, shows: getComputedStyle(e, "::after").content };
    }, [index, sideways]);
    check(`${name}: ${demo}: after items were added at both ends, Go to index ${index} shows that item ${sideways ? "in the middle" : "first"}`,
      at !== null && at.from > -3 && at.from < 30, at ? `${at.from.toFixed(1)}px from there` : "it isn't rendered");
    check(`${name}: ${demo}: and the item says its index`, at !== null && at.shows.includes("index"), at?.shows);
  }
}

// The parts: independent of each other, so one that throws is one failed check and the others still report.
const jobs = [];
const job = (label, run, options) => { if (!only || label.includes(only)) jobs.push({ label, run, options }); };
for (const layout of layouts) {
  job(`${layout.demo}: what is on screen stays`, page => holdsStill(page, layout));
  job(`${layout.demo}: at the edges`, page => edges(page, layout));
  if (layout.jump) job(`${layout.demo}: goes to an index`, page => goes(page, layout));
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
  const hud = await page.locator("#hud").textContent();
  check("Paged data: the demo opens with its first page, not on failures", / 0 failed /.test(hud), hud);
  await page.locator("main select").nth(1).selectOption("0");
  await button(page, "Go").click();
  await page.waitForFunction(() => t.items(t.scroller()).some(e => e.dataset.index === "50000" && /#\d+/.test(e.textContent)), null, { timeout: 10000 });
  await settle(page);
  await page.evaluate(() => t.mark());
  await stays(page, "Paged data: Refresh after rows were added at the top finds the row read again", () =>
    button(page, "Server adds 5 at the top + Refresh").click());
});

// What the demo is there to show: a reactive mail changes on its own, a plain one takes a new list and a new row; and
// with either the focus and the place stay.
job("Inbox: changes", async page => {
  await openDemo(page, "Inbox");
  await page.getByLabel("Go to index").fill("300");
  await button(page, "Go").click();
  await settle(page);
  const row = index => page.locator(`article[data-index="${index}"]`);
  const focus = () => page.evaluate(() => [document.activeElement.closest("article")?.dataset.index, document.activeElement.textContent.trim()].join(" "));
  for (const [kind, redrawn, read] of [["reactive", 0, "no"], ["plain", 1, "yes"]]) {
    await page.locator("[data-kind]").selectOption(kind);
    await settle(page);
    check(`${name}: Inbox: ${kind}: choosing the kind keeps the place`, await row(300).isVisible());
    await page.evaluate(() => t.mark());
    const cost = () => page.locator("#cost").textContent();

    await row(302).getByRole("button", { name: "Star" }).focus();
    await page.keyboard.press("Enter");
    await settle(page);
    check(`${name}: Inbox: ${kind}: a star redraws ${redrawn} rows`, await cost() === `Star: ${redrawn} rows drawn, list ${read === "yes" ? "re-read" : "not read"}`, await cost());
    check(`${name}: Inbox: ${kind}: and shows`, await row(302).locator(".star").getAttribute("aria-pressed") === "true");
    check(`${name}: Inbox: ${kind}: and keeps the focus`, await focus() === "302 ★", await focus());

    const was = await row(303).locator(".new").count();
    await row(303).getByRole("button", { name: /^Mark/ }).focus();
    await page.keyboard.press("Enter");
    await settle(page);
    check(`${name}: Inbox: ${kind}: reading a mail redraws ${redrawn} rows`, (await cost()).startsWith(`Read: ${redrawn} rows drawn`), await cost());
    check(`${name}: Inbox: ${kind}: and shows`, await row(303).locator(".new").count() === 1 - was);
    check(`${name}: Inbox: ${kind}: and keeps the focus`, (await focus()).startsWith("303 Mark"), await focus());

    const next = await row(304).locator(".mail-text div").textContent();
    await row(303).getByRole("button", { name: "Archive" }).focus();
    await page.keyboard.press("Enter");
    await settle(page);
    check(`${name}: Inbox: ${kind}: archiving goes on to the next mail`, await focus() === "303 Archive" && await row(303).locator(".mail-text div").textContent() === next, await focus());
    check(`${name}: Inbox: ${kind}: nothing above it moved`, (await page.evaluate(() => t.moved())).worst < 1);
    // Back to where the next kind starts.
    await row(302).getByRole("button", { name: "Star" }).click();
  }
});

// A click in a row answers in that row alone, also once rows have come, gone out of view and come back: one that is gone
// must not act on the page any more, where its button's place may be another row's by now.
for (const [demo, add, buttons, kinds] of [
  ["Inbox", "New mail", ["Mark", "Star", "Archive"], ["reactive", "plain"]],
  ["Feed", "Prepend", ["Show"], [null]],
  ["Page feed", "Prepend", ["Show"], [null]],
]) {
  job(`${demo}: clicks on new rows`, async page => {
    await page.addInitScript(() => {
      globalThis.focused = [];
      const focus = HTMLElement.prototype.focus;
      HTMLElement.prototype.focus = function (...a) {
        focused.push(this.closest("[data-index]")?.dataset.index);
        return focus.apply(this, a);
      };
    });
    await openDemo(page, demo);
    const scroll = async to => {
      await page.evaluate(to => {
        const s = t.scroller();
        if (getComputedStyle(s).overflowY === "visible") scrollTo(0, scrollY + s.getBoundingClientRect().top - 300 + to);
        else s.scrollTop = to;
      }, to);
      await page.waitForTimeout(400);
    };
    for (const kind of kinds) {
      if (kind) await page.locator("[data-kind]").selectOption(kind);
      for (let i = 0; i < 4; i++) await button(page, add).click();
      for (const to of [2500, 0, 1500, 0]) await scroll(to);
      if (demo !== "Page feed") await page.evaluate(() => t.scroller().scrollIntoView({ block: "center" }));
      await settle(page);
      for (const what of buttons) {
        for (let nth = 0; nth < 3; nth++) {
          // The nth such button that is well in view, and the first row, which a click further down must leave alone.
          const at = await page.evaluate(([what, nth]) => {
            const s = t.scroller(), inPage = getComputedStyle(s).overflowY === "visible", v = s.getBoundingClientRect();
            const [top, bottom] = [Math.max(inPage ? 300 : v.top, 80), Math.min(inPage ? innerHeight : v.bottom, innerHeight)];
            const found = [...s.querySelectorAll("[data-index] button")]
              .filter(b => (b.getAttribute("aria-label") ?? b.textContent.trim()).startsWith(what))
              .map(b => ({ b, r: b.getBoundingClientRect() })).filter(x => x.r.top > top + 4 && x.r.bottom < bottom - 4)
              .sort((a, b) => a.r.top - b.r.top)[nth];
            if (!found) return null;
            focused.length = 0;
            globalThis.watchedRow = found.b.closest("[data-index]");
            globalThis.watchedIndex = watchedRow.dataset.index;
            globalThis.watchedTop = watchedRow.getBoundingClientRect().top;
            return { x: found.r.left + found.r.width / 2, y: found.r.top + found.r.height / 2, index: watchedIndex };
          }, [what, nth]);
          const label = `${name}: ${demo}:${kind ? ` ${kind}:` : ""} ${what} number ${nth + 1} after new rows`;
          if (!at) {
            check(`${label}: there is one to click`, nth > 0, "none in view");
            break;
          }
          await page.mouse.click(at.x, at.y);
          await page.waitForTimeout(400);
          const after = await page.evaluate(() => {
            const row = document.querySelector(`[data-virtual-list] [data-index="${watchedIndex}"]`);
            return { focused: [...focused], moved: row ? row.getBoundingClientRect().top - watchedTop : null };
          });
          check(`${label}: no other row takes the focus`, after.focused.every(i => i === at.index), `row ${at.index}, focus went to ${after.focused}`);
          check(`${label}: it stays where it is`, after.moved !== null && Math.abs(after.moved) <= slack, `moved ${after.moved}`);
        }
      }
    }
  });
}

// The number boxes: Enter does what the button beside the box does, and the quick picks fill the box and go.
const total = page => page.evaluate(() => Number(/^[\d,]+/.exec(document.querySelector("#hud").textContent)[0].replaceAll(",", "")));
const inView = (page, index) => page.evaluate(index => {
  const s = t.scroller(), e = s.querySelector(`[data-index="${index}"]`);
  if (!e) return false;
  const r = e.getBoundingClientRect(), v = getComputedStyle(s).overflowY === "visible" ? { top: 0, bottom: innerHeight, left: 0, right: innerWidth } : s.getBoundingClientRect();
  return r.bottom > v.top + 1 && r.top < v.bottom - 1 && r.right > v.left + 1 && r.left < v.right - 1;
}, index);
for (const demo of ["Feed", "Page feed", "Inbox", "Grid", "Masonry", "Carousel", "Paged data"]) {
  job(`${demo}: Enter and the quick picks`, async page => {
    await openDemo(page, demo);
    await settle(page);
    const box = page.getByLabel("Go to index");
    check(`${name}: ${demo}: the index is a number box`, await box.getAttribute("type") === "number");
    await box.fill("300");
    await box.press("Enter");
    await settle(page);
    check(`${name}: ${demo}: Enter goes to the index`, await inView(page, 300), await page.locator("#hud").textContent());
    check(`${name}: ${demo}: and stays in the box`, await box.evaluate(e => e === document.activeElement));
    const places = {};
    for (const pick of ["Last", "Middle", "First"]) {
      await button(page, pick).click();
      await settle(page);
      places[pick] = Number(await box.inputValue());
      check(`${name}: ${demo}: ${pick} fills the box and goes there`, await inView(page, places[pick]), `${places[pick]}: ${await page.locator("#hud").textContent()}`);
    }
    check(`${name}: ${demo}: the picks are the ends and the middle`, places.First === 0 && places.Middle === Math.floor(places.Last / 2) && places.Last > 300, JSON.stringify(places));
    await box.fill("99999999");
    await box.press("Enter");
    await settle(page);
    check(`${name}: ${demo}: past the end is the last item`, Number(await box.inputValue()) === places.Last && await inView(page, places.Last), await box.inputValue());
  });
}
job("Batch boxes: Enter adds", async page => {
  for (const [demo, label] of [["Feed", "Batch"], ["Inbox", "Batch"], ["Contacts", "Group of"], ["Grid", "Batch"], ["Masonry", "Batch"], ["Carousel", "Batch"]]) {
    await openDemo(page, demo);
    await settle(page, 300);
    const [before, box] = [await total(page), page.getByLabel(label)];
    check(`${name}: ${demo}: ${label} is a number box`, await box.getAttribute("type") === "number");
    await box.fill("3");
    await box.press("Enter");
    await page.waitForTimeout(300);
    // A group of contacts brings its header.
    const added = demo === "Contacts" ? 4 : 3;
    check(`${name}: ${demo}: Enter in ${label} adds that many`, await total(page) === before + added, `${before} > ${await total(page)}`);
    if (demo !== "Feed") continue;
    await page.getByLabel("at index").fill("1");
    await page.getByLabel("at index").press("Enter");
    await page.waitForTimeout(300);
    check(`${name}: ${demo}: Enter in the insert box inserts`, await total(page) === before + 6, `${before} > ${await total(page)}`);
  }
});

// A long inbox: up to what the browser can scroll, and at that length it still answers in place. The times are printed,
// not checked: they are the test machine's.
job("Inbox: 100,000 mails and more", async page => {
  await openDemo(page, "Inbox");
  await settle(page, 300);
  const timed = async (what, act) => {
    await page.evaluate(() => addEventListener("click", () => {
      const from = performance.now();
      globalThis.took = null;
      requestAnimationFrame(() => setTimeout(() => globalThis.took = performance.now() - from));
    }, { capture: true, once: true }));
    await act();
    await page.waitForFunction(() => globalThis.took != null, null, { timeout: 60000 });
    console.log(`time ${name}: Inbox: ${await total(page)} mails: ${what}: ${Math.round(await page.evaluate(() => took))} ms`);
  };
  const answers = async kind => {
    const count = await total(page);
    await timed(`${kind}: go to the last`, () => button(page, "Last").click());
    await settle(page, 300);
    const last = page.locator(`article[data-index="${count - 1}"]`);
    check(`${name}: Inbox: ${count} ${kind} mails: the last can be reached`, await inView(page, count - 1) && Math.abs(await page.evaluate(() => t.toEnd())) <= 4, `${await page.evaluate(() => t.toEnd())}px: ${await page.locator("#hud").textContent()}`);
    // In the list: the click may scroll the window. (And a browser keeps places this far down to 2 pixels or so.)
    const inList = () => last.evaluate(e => e.getBoundingClientRect().top - t.scroller().getBoundingClientRect().top);
    const place = await inList();
    // It may have a star already, from when it was another kind.
    const pressed = () => last.locator(".star").getAttribute("aria-pressed");
    const starred = await pressed();
    await timed(`${kind}: star one`, () => last.getByRole("button", { name: /^Star/ }).click());
    await page.waitForTimeout(200);
    check(`${name}: Inbox: ${count} ${kind} mails: a star shows, and the mail stays`, await pressed() !== starred && Math.abs(await inList() - place) <= slack, `${place} > ${await inList()}`);
    await timed(`${kind}: mark all read`, () => button(page, "Mark all read").click());
    await timed(`${kind}: mark all unread`, () => button(page, "Mark all unread").click());
    await timed(`${kind}: new mail`, () => button(page, "New mail").click());
  };
  await timed("append 100,000", () => button(page, "+100,000").click());
  check(`${name}: Inbox: 100,000 more are added`, await total(page) === 110000 && await page.getByLabel("Batch").inputValue() === "100000", `${await total(page)}`);
  await answers("reactive");
  await page.locator("[data-kind]").selectOption("plain");
  await settle(page, 300);
  await answers("plain");
  await page.locator("[data-kind]").selectOption("reactive");
  await settle(page, 300);
  for (let i = 0; i < 12 && !(await page.locator("#cost").textContent()).includes("the most this browser"); i++) {
    await button(page, "+100,000").click();
    await page.waitForTimeout(500);
  }
  const most = await total(page);
  check(`${name}: Inbox: it says when the browser can't scroll more`, most >= 150000 && (await page.locator("#cost").textContent()).includes("the most this browser"), `${most}: ${await page.locator("#cost").textContent()}`);
  await answers("reactive");
});

// What each example says of the browser's limit is what this browser has.
job("the browser's limit", async page => {
  for (const demo of all) {
    await openDemo(page, demo);
    await page.waitForFunction(() => /[1-9]/.test(document.querySelector(".limits summary")?.textContent), null, { timeout: 15000 }).catch(() => {});
    const line = await page.locator(".limits summary").textContent();
    const before = await page.evaluate(() => t.scroller().getBoundingClientRect().top);
    await page.locator(".limits summary").click();
    const rows = await page.locator(".limits-panel tbody tr").evaluateAll(all => all.map(r => [...r.cells].map(c => c.textContent)));
    console.log(`limit ${name}: ${demo}: ${line} | ${rows.map(r => r.join(", ")).join(" | ")}`);
    const known = rows.find(r => r[0].includes(name === "firefox" ? "Firefox" : "Chrome"));
    check(`${name}: ${demo}: the note has this browser's limit`, /^Browser limit: about [\d,]+ \w+$/.test(line) && rows.length === 3 && rows[0][1] === known[1] && rows[0][2] === known[2], JSON.stringify([line, rows]));
    check(`${name}: ${demo}: the open note leaves the list where it is`, await page.evaluate(() => t.scroller().getBoundingClientRect().top) === before);
  }
  await audit(page, "the open note");
  await page.setViewportSize({ width: 320, height: 640 });
  check(`${name}: at 320px the open note fits`, await page.evaluate(() => { const r = document.querySelector(".limits-panel").getBoundingClientRect(); return r.left >= 0 && r.right <= innerWidth && document.documentElement.scrollWidth <= innerWidth; }));
});

for (const demo of ["Feed", "Page feed", "Contacts", "Grid", "Masonry", "Carousel"]) job(`${demo}: as long as the browser allows`, async page => {
  await openDemo(page, demo);
  await settle(page, 300);
  await page.getByLabel(demo === "Contacts" ? "Group of" : "Batch").fill("9000000");
  const full = async () => (await page.locator("#hud").textContent()).includes("the most this browser can scroll");
  for (let i = 0; i < 5 && !await full(); i++) {
    await button(page, "Append").click();
    await page.waitForTimeout(500);
  }
  const most = await total(page);
  check(`${name}: ${demo}: it stops, and says so`, await full() && most > 50000, `${most}: ${await page.locator("#hud").textContent()}`);
  if (demo === "Contacts") await page.locator("main [data-hold]").selectOption("End");
  else await button(page, "Last").click();
  await settle(page, 300);
  check(`${name}: ${demo}: the last of ${most} can be reached`, await inView(page, most - 1), await page.locator("#hud").textContent());
});

job("Inbox: mails start unread", async page => {
  const state = () => page.evaluate(() => [document.querySelector("#hud").textContent.split(" · ").slice(0, 2).join(), t.items(t.scroller()).filter(e => !e.querySelector(".new")).length].join());
  await openDemo(page, "Inbox");
  await settle(page, 300);
  check(`${name}: Inbox: every mail starts unread`, await state() === "10,000 mails,10,000 unread,0", await state());
  await page.locator('article[data-index="0"]').getByRole("button", { name: /^Mark read/ }).click();
  await button(page, "New mail").click();
  await button(page, "Append").click();
  await page.waitForTimeout(300);
  check(`${name}: Inbox: until it is marked, new and older ones too`, (await state()).startsWith("10,051 mails,10,050 unread"), await state());
  for (const kind of ["reactive", "plain"]) {
    await page.locator("[data-kind]").selectOption(kind);
    await settle(page, 300);
    const rows = await page.locator("article[data-index]").count();
    await button(page, "Mark all read").click();
    await page.waitForTimeout(300);
    check(`${name}: Inbox: ${kind}: all marked read`, await state() === `10,051 mails,0 unread,${rows}`, `${await state()} of ${rows}`);
    await button(page, "Mark all unread").click();
    await page.waitForTimeout(300);
    check(`${name}: Inbox: ${kind}: all marked unread`, await state() === "10,051 mails,10,051 unread,0", await state());
  }
  await openDemo(page, "Inbox");
  await settle(page, 300);
  check(`${name}: Inbox: and again after a reload`, await state() === "10,000 mails,10,000 unread,0", await state());
});

// With the mouse, on a mail the list's edge cuts through: a browser that focuses a button it only partly shows scrolls it
// to the middle, which looks as if the list was loaded again. The
// app moves the focus itself, as a mail that changed can be a new row.
for (const width of [1440, 390]) {
  job(`Inbox: clicks at the edge, ${width} wide`, async page => {
    await page.setViewportSize({ width, height: 900 });
    await openDemo(page, "Inbox");
    const boxTop = () => page.evaluate(() => t.scroller().getBoundingClientRect().top);
    for (const [kind, slackHere] of [["reactive", slack], ["plain", 40]]) {
      await page.locator("[data-kind]").selectOption(kind);
      for (const what of ["Mark", "Star", "Archive"]) {
        await page.evaluate(() => { const s = t.scroller(); s.scrollIntoView({ block: "center" }); s.scrollTop = 3000; });
        await settle(page, 300);
        // Scrolls until the list's end cuts through the button, 12 pixels of it in view.
        const at = await page.evaluate(async what => {
          const s = t.scroller(), end = () => s.getBoundingClientRect().bottom;
          const button = e => [...e.querySelectorAll("button")].find(b => b.getAttribute("aria-label").startsWith(what));
          const row = t.items(s).filter(e => button(e).getBoundingClientRect().top > end() - 60)[0];
          s.scrollTop += button(row).getBoundingClientRect().top + 12 - end();
          await new Promise(done => setTimeout(done, 400));
          const r = button(row).getBoundingClientRect();
          globalThis.above = t.items(s).filter(e => e.getBoundingClientRect().bottom < end() - 60).at(-1);
          globalThis.aboveTop = globalThis.above.getBoundingClientRect().top;
          return { x: r.left + r.width / 2, y: end() - 6, cut: end() - r.top };
        }, what);
        const [top, cost] = [await boxTop(), await page.locator("#cost").textContent()];
        await page.mouse.click(at.x, at.y);
        await page.waitForTimeout(500);
        const moved = await page.evaluate(() => globalThis.above.isConnected ? globalThis.above.getBoundingClientRect().top - globalThis.aboveTop : null);
        const says = await page.locator("#cost").textContent();
        const label = `${name}: Inbox: ${width} wide: ${kind}: ${what} on a mail cut off at the end`;
        const allowed = what === "Archive" ? 40 : slackHere;
        check(`${label} was clicked`, says.startsWith(what === "Mark" ? "Read:" : `${what}:`), `${cost} > ${says}, ${at.cut} px in view`);
        check(`${label}: the list stays`, moved !== null && Math.abs(moved) <= allowed, `moved ${moved}`);
        check(`${label}: and so does its box`, Math.abs(await boxTop() - top) < 1, `${top} > ${await boxTop()}`);
      }
    }
  });
}

job("Infinite", async page => {
  await openDemo(page, "Infinite");
  const posts = () => page.locator("#hud").textContent().then(s => Number(/^([\d,]+) of/.exec(s)[1].replaceAll(",", "")));
  await button(page, "To the end").click();
  await page.waitForFunction(() => parseInt(document.querySelector("#hud").textContent.replaceAll(",", "")) > 30, null, { timeout: 8000 });
  await page.locator("main input[type=checkbox]").check();
  await button(page, "To the end").click();
  await page.waitForSelector("[data-load-error]", { timeout: 15000 });
  const failedAt = await posts();
  await page.locator("main input[type=checkbox]").uncheck();
  await page.locator("[data-load-error] button").click();
  await page.waitForFunction(n => parseInt(document.querySelector("#hud").textContent.replaceAll(",", "")) > n, failedAt, { timeout: 8000 });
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
const all = Object.keys(examples);
job("the timing strip", async page => {
  await openOverview(page, app);
  // In each frame, so just before it is drawn: a strip that came later would move the demo under it.
  await page.evaluate(() => {
    window.late = new Set();
    const frame = () => {
      if (document.querySelector("[data-timing]:empty")) late.add(document.querySelector("h1").textContent);
      requestAnimationFrame(frame);
    };
    frame();
  });
  for (const demo of all) {
    await page.locator(".examples-nav").getByRole("link", { name: demo, exact: true }).click();
    await showsDemo(page, demo);
    await page.waitForTimeout(100);
  }
  const late = await page.evaluate(() => [...window.late]);
  check(`${name}: the timing strip has its place before a page is drawn`, late.length === 0, `late on ${late.join(", ")}`);
});
const tooWide = page => page.evaluate(() => document.documentElement.scrollWidth - innerWidth);
// What sticks out furthest on the right, for the message of a check that fails.
const widest = page => page.evaluate(() => {
  const right = e => e.getBoundingClientRect().right;
  const e = [...document.querySelectorAll("main *")].reduce((a, b) => right(b) > right(a) + 0.1 ? b : a);
  return `<${e.localName} class="${e.className}"> ends at ${right(e).toFixed(1)}px`;
});
for (const demo of all) {
  job(`${demo}: accessibility`, async page => {
    await openDemo(page, demo);
    const blank = await page.evaluate(() => [...document.querySelectorAll("select")].filter(s => s.selectedIndex < 0).length);
    check(`${name}: ${demo}: every drop-down shows what is chosen`, blank === 0, `${blank} blank`);
    await sources(page);
    await settle(page, 1500);
    await audit(page, demo);
  });
}
for (const [width, height] of [[1920, 1080], [1500, 900], [1100, 800], [820, 1000], [375, 760], [320, 640]]) job(`at ${width}px`, async page => {
  await page.setViewportSize({ width, height });
  await openOverview(page, app);
  check(`${name}: the overview at ${width}px: the page doesn't scroll sideways`, await tooWide(page) <= 0, `${await tooWide(page)}px too wide`);
  await audit(page, `the overview at ${width}px`);
  for (const demo of all) {
    await openDemo(page, demo);
    await sources(page);
    await page.waitForTimeout(200);
    const over = await tooWide(page);
    check(`${name}: ${demo} at ${width}px: the page doesn't scroll sideways`, over <= 0, over <= 0 ? "" : `${over}px too wide: ${await widest(page)}`);
    const list = await page.evaluate(() => { const r = t.scroller().getBoundingClientRect(); return { width: r.width, left: r.left, right: innerWidth - r.right }; });
    check(`${name}: ${demo} at ${width}px: the list has room and is whole`, list.width >= Math.min(270, width * .75) && list.left >= 0 && list.right >= 0, JSON.stringify(list));
  }
});

// ---- The site around the demos

// Until every source block has its file.
const sources = page => page.waitForFunction(() => {
  const views = document.querySelectorAll(".sources .source-view");
  return views.length > 2 && [...views].every(v => v.querySelector("pre"));
}, null, { timeout: 10000 });

// On a wide screen the list is what a visitor sees first, not what is above it.
job("wide: the list is high on the page", async page => {
  for (const [width, height] of [[1709, 975], [1920, 1080], [1500, 900]]) {
    await page.setViewportSize({ width, height });
    for (const demo of all.filter(d => d !== "Page feed")) {
      await openDemo(page, demo);
      await page.waitForSelector("#timing");
      const at = await page.evaluate(() => {
        const box = e => e.getBoundingClientRect(), one = s => box(document.querySelector(s));
        const [timing, lead, title, live] = [one("#timing"), one(".example > .lead"), one(".example h1"), one(".live")];
        const over = (a, b) => a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;
        return { list: Math.round(box(t.scroller()).top), overlap: over(timing, lead) || over(timing, live) || (timing.left < title.left + 200), wide: document.documentElement.scrollWidth - innerWidth };
      });
      // The feed has the most controls. At 1500 they wrap onto more rows, how many depends on the font.
      check(`${name}: at ${width}x${height} ${demo} starts in the upper part`, at.list < height * ((demo === "Feed" ? .7 : .6) + (width === 1500 ? (demo === "Inbox" ? .13 : .06) : 0)), `at ${at.list}`);
      check(`${name}: at ${width}x${height} ${demo}: the timing covers nothing`, !at.overlap && at.wide <= 0, JSON.stringify(at));
    }
  }
  await page.setViewportSize({ width: 1709, height: 975 });
  await openDemo(page, "Inbox");
  await settle(page, 300);
  const top = () => page.evaluate(() => t.scroller().getBoundingClientRect().top);
  const was = await top();
  for (const press of ["Mark all read", "Mark all unread", "Append", "New mail", "+100,000", "Last", "First"]) {
    await button(page, press).click();
    await page.waitForTimeout(250);
    check(`${name}: wide: Inbox: ${press} leaves the list where it is on the page`, Math.abs(await top() - was) < 1, `${was} > ${await top()}`);
    check(`${name}: wide: Inbox: ${press}: the list is as wide as the controls`, await page.evaluate(() => {
      const [a, b] = [document.querySelector(".controls"), t.scroller()].map(e => e.getBoundingClientRect());
      return Math.abs(a.left - b.left) < 1 && Math.abs(a.right - b.right) < 1;
    }));
  }
});

job("example picker", async page => {
  await openOverview(page, app);
  for (const width of [1920, 1440, 1100, 875, 768, 720, 375, 320]) {
    await page.setViewportSize({ width, height: 800 });
    // Beside the example, or on a phone in a menu above it.
    const menu = page.locator(".examples-toggle");
    const beside = await page.evaluate(() => document.querySelector(".examples-nav").getBoundingClientRect().right <= document.querySelector(".examples-main").getBoundingClientRect().left);
    check(`${name}: at ${width}px the examples are ${width > 720 ? "on the left" : "in a menu"}`, beside === width > 720 && await menu.isVisible() === width <= 720);
    if (width <= 720 && await menu.getAttribute("aria-expanded") === "false") await menu.click();
    const cut = await page.evaluate(names => {
      const links = [...document.querySelectorAll(".examples-nav nav a")];
      const lost = names.filter(n => !links.some(l => { const r = l.getBoundingClientRect(); return l.textContent === n && r.width > 0 && r.left >= 0 && r.right <= innerWidth; }));
      return lost.join();
    }, ["Overview", ...all]);
    check(`${name}: at ${width}px every example can be picked`, cut === "", `not: ${cut}`);
  }
  await page.locator(".examples-nav").getByRole("link", { name: "Chat", exact: true }).click();
  await showsDemo(page, "Chat");
  check(`${name}: picking one closes the menu, which then names it`, await page.evaluate(() => {
    const menu = document.querySelector(".examples-toggle");
    return menu.textContent === "Chat" && menu.getAttribute("aria-expanded") === "false" && !document.querySelector(".examples-nav nav").offsetHeight;
  }));
  await openOverview(page, app);
  await page.locator(".examples-toggle").click();
  await audit(page, "the menu on a phone");
  check(`${name}: the overview has a card for each`, await page.locator(".example-card").count() === all.length);
});

// From page to page inside the app, as opposed to openDemo, which loads each from its address.
job("navigation", async page => {
  const link = demo => page.locator(".examples-nav").getByRole("link", { name: demo, exact: true });
  await openOverview(page, app);
  let loads = 0;
  page.on("load", () => loads++);
  for (const demo of all) {
    await link(demo).click();
    await showsDemo(page, demo);
    const now = await page.evaluate(() => ({ title: document.title, heading: document.querySelector("h1").textContent, focus: document.activeElement.tagName,
      current: document.querySelector(".examples-nav .active")?.textContent, top: scrollY }));
    check(`${name}: ${demo}: a click opens it at its top, named in the title, with the focus on its heading`,
      now.title.startsWith(demo) && now.heading === demo && now.focus === "H1" && now.current === demo && now.top === 0, JSON.stringify(now));
  }
  await page.goBack();
  await showsDemo(page, all.at(-2));
  check(`${name}: back opens the one before, and the app never loaded again`, loads === 0, `${loads} loads`);

  // The feed opens where it was left.
  await link("Feed").click();
  await showsDemo(page, "Feed");
  await wheel(page, 3000);
  await settle(page);
  const left = await page.evaluate(() => t.mark());
  await link("Grid").click();
  await showsDemo(page, "Grid");
  await link("Feed").click();
  await showsDemo(page, "Feed");
  await settle(page);
  check(`${name}: Feed: it opens where it was left`, await page.evaluate(() => t.mark()) === left);

  // From the keyboard, past the sidebar.
  await page.reload();
  await showsDemo(page, "Feed");
  await page.keyboard.press("Tab");
  if (name === "webkit") await page.locator(".skip").focus(); // Safari's Tab goes to buttons only when the user asks for it.
  check(`${name}: the first Tab offers to skip to the example`, await page.evaluate(() => document.activeElement.className === "skip" && document.activeElement.getBoundingClientRect().top >= 0));
  await page.keyboard.press("Enter");
  check(`${name}: and it does`, await page.evaluate(() => document.activeElement.className === "examples-main"));
});

job("sources", async page => {
  for (const demo of all) {
    await openDemo(page, demo);
    await sources(page);
    const shown = await page.evaluate(() => [...document.querySelectorAll(".sources .code")].map(c => ({
      file: c.querySelector(".code-caption").textContent, text: c.querySelector("pre").textContent, tokens: c.querySelectorAll("pre span").length })));
    check(`${name}: ${demo}: its markup comes first, with the list in it`, shown[0].file.endsWith(".nwui") && /= NetWasm\.UI\.Contrib\.Virtual(List|Grid|Masonry)</.test(shown[0].text), shown[0].file);
    check(`${name}: ${demo}: every file is shown, highlighted`, shown.length >= 3 && shown.every(s => s.text.length > 200 && s.tokens > 5), shown.map(s => `${s.file} ${s.text.length}`).join());
  }
});

job("wide: the source beside the demo", async page => {
  await page.setViewportSize({ width: 1600, height: 1000 });
  await openDemo(page, "Feed");
  await sources(page);
  const at = await page.evaluate(() => {
    const box = s => { const r = document.querySelector(s).getBoundingClientRect(); return { left: r.left, right: r.right, height: r.height }; };
    return { live: box(".live"), sources: box(".sources") };
  });
  check(`${name}: at 1600px the source is beside the demo, as tall as it`, at.sources.left >= at.live.right && Math.abs(at.sources.height - at.live.height) < 1, JSON.stringify(at));
  await audit(page, "Feed at 1600px");
});

// ---- Right to left

// The whole site mirrored, on a wide window and on a phone: the sidebar on the right, nothing sticking out, no
// accessibility fault, and the way to the far end and back.
for (const demo of all) job(`${demo}, right to left`, async rtl => {
  await openDemo(rtl, demo);
  await sources(rtl);
  const order = await rtl.evaluate(() => {
    const box = s => document.querySelector(s).getBoundingClientRect();
    return { nav: box(".examples-nav").left, main: box(".examples-main").right, code: getComputedStyle(document.querySelector(".code pre")).direction };
  });
  check(`${name}: ${demo}, right to left: the examples are on the right, and code still reads from the left`, order.nav >= order.main && order.code === "ltr", JSON.stringify(order));
  await settle(rtl);
  await audit(rtl, `${demo}, right to left`);
  for (const [width, height] of [[1440, 1000], [375, 760]]) {
    await rtl.setViewportSize({ width, height });
    await settle(rtl, 300);
    const over = await tooWide(rtl);
    check(`${name}: ${demo}, right to left at ${width}px: the page doesn't scroll sideways`, over <= 0, `${over}px too wide`);
    const list = await rtl.evaluate(() => { const r = t.scroller().getBoundingClientRect(); return { width: r.width, left: r.left, right: innerWidth - r.right }; });
    check(`${name}: ${demo}, right to left at ${width}px: the list has room and is whole`, list.width >= Math.min(270, width * .75) && list.left >= 0 && list.right >= 0, JSON.stringify(list));
  }
}, { rtl: true });
job("Table, right to left", async rtl => {
  await holdsStill(rtl, layouts.find(l => l.demo === "Table"), " (right to left)");
  const cells = await rtl.evaluate(() => [...document.querySelectorAll("tr[data-index] td")].slice(0, 2).map(c => c.getBoundingClientRect().left));
  check(`${name}: right to left, a table's columns run from the right`, cells[0] > cells[1], cells.join(", "));
}, { rtl: true });
// An app that changes its language while it is open: the lists on the page turn round without being made again.
for (const demo of ["Carousel", "Masonry", "Grid", "Feed"]) job(`${demo}, turned round while open`, async page => {
  await openDemo(page, demo);
  for (const dir of ["rtl", "ltr"]) {
    await page.evaluate(d => { document.documentElement.dir = d; }, dir);
    await settle(page, 300);
    await page.getByLabel("Go to index").fill(dir === "rtl" ? "700" : "300");
    await button(page, "Go").first().click();
    await settle(page);
    const wanted = dir === "rtl" ? 700 : 300;
    const at = await page.evaluate(i => {
      const e = t.items(t.scroller()).find(x => Number(x.dataset.index) === i);
      if (!e) return null;
      // How far the item is from where the demo puts it: at the view's start, or in the middle of the carousel's.
      const v = t.scroller().getBoundingClientRect(), r = e.getBoundingClientRect();
      return document.querySelector("[data-example=carousel]") ? (r.left + r.right - v.left - v.right) / 2 : t.place(e);
    }, wanted);
    check(`${name}: ${demo}: a jump finds its item after the page turned to ${dir}`, at !== null && Math.abs(at) < 20, `item ${wanted} is ${at}px off`);
  }
});
job("Carousel, right to left", async rtl => {
  await holdsStill(rtl, layouts.find(l => l.demo === "Carousel"), " (right to left)");
  await openDemo(rtl, "Carousel");
  const start = await rtl.evaluate(() => {
    const s = t.scroller().getBoundingClientRect(), r = t.items(t.scroller())[0].getBoundingClientRect();
    return s.right - r.right;
  });
  check(`${name}: right to left, the carousel starts at the right edge`, start >= 0 && start < 20, `${start}px from it`);
}, { rtl: true });
// Where a lane of the masonry has a hole in the view (null when none has): more than the gap of 10px between two tiles, or
// a lane that starts below the view's top or ends above its bottom.
const hole = page => page.evaluate(() => {
  const s = t.scroller(), lanes = {};
  for (const e of t.items(s)) {
    const top = t.place(e);
    (lanes[e.dataset.lane] ??= []).push({ index: Number(e.dataset.index), top, bottom: top + e.getBoundingClientRect().height });
  }
  if (Object.keys(lanes).length < 2) return "fewer than 2 lanes";
  for (const [lane, tiles] of Object.entries(lanes)) {
    let reached = 0;
    for (const tile of tiles.sort((a, b) => a.top - b.top)) {
      if (tile.top - reached > 12 && tile.top < s.clientHeight && reached >= 0) return JSON.stringify({ lane, reached, tile });
      reached = Math.max(reached, tile.bottom);
    }
    if (reached < s.clientHeight - 12) return JSON.stringify({ lane, reached, end: s.clientHeight });
  }
  return null;
});
job("Masonry: 20,000 tiles", async page => {
  await openDemo(page, "Masonry");
  await page.getByLabel("Batch").fill("5000");
  for (let i = 0; i < 3; i++) await button(page, "Append").click();
  await settle(page);

  // Straight to the middle, as dragging the scrollbar does, then up and down through tiles never seen.
  await page.evaluate(() => { const s = t.scroller(); s.dispatchEvent(new PointerEvent("pointerdown")); s.scrollTop = s.scrollHeight / 2; });
  await settle(page);
  let found = await hole(page);
  check(`${name}: Masonry: 20,000 tiles: the middle has no hole`, found === null, found ?? "");
  for (const down of [-1500, -1500, 2500]) {
    await wheel(page, down);
    await settle(page);
    found = await hole(page);
    check(`${name}: Masonry: 20,000 tiles: nor after scrolling ${down}px from there`, found === null, found ?? "");
  }
  await page.getByLabel("Batch").fill("10");
  await page.evaluate(() => t.mark());
  await stays(page, "Masonry: 20,000 tiles: Prepend in the middle keeps every tile in place", () => button(page, "Prepend").click());

  // Twice: the pictures there load only once the end is shown, and make it longer.
  for (let i = 0; i < 2; i++) {
    await page.evaluate(() => { const s = t.scroller(); s.dispatchEvent(new PointerEvent("pointerdown")); s.scrollTop = s.scrollHeight; });
    await settle(page);
  }
  check(`${name}: Masonry: 20,000 tiles: the end shows the last tile`, await page.evaluate(() => t.items(t.scroller()).some(e => e.dataset.index === "20009")));
});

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
