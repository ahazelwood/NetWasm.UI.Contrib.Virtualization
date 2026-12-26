// The timing strip above each demo: what the list on screen costs, measured in the page itself.
//
// - Frames: the time between animation frames over the last 2 s (fps, median, p95, the worst, and frames over 50 ms).
// - Scroll work: how long the app's own scroll handling takes (C# and its DOM updates): from a capture-phase listener
//   on the window, which runs before the app's listener on the scroller, to a listener on the same scroller added after
//   the app's, which runs after it. In page mode the same, on the window.
// - Last action: from a click or key to the next frame after it, layout included.
// - DOM: rows rendered and nodes inside the list. Memory: the JS heap where the browser reports it.
// Loaded before the app: it starts measuring once the app has rendered a list, and follows a new one when the page changes.
// A button hides the numbers and shows them again; the choice is remembered for the next visit.

const panel = document.createElement("div");
panel.id = "timing";
panel.setAttribute("role", "group");
panel.setAttribute("aria-label", "Timing");
const toggle = document.createElement("button");
toggle.type = "button";
toggle.className = "timing-toggle";
const text = document.createElement("div");
text.className = "timing-text";
panel.append(toggle, text);

// On a phone or a tablet the numbers would push the demo off the screen: there they start hidden.
// A browser set to keep nothing throws when asked: the strip then starts the same way on every visit.
const saved = () => { try { return localStorage.getItem("virtual-feed-stats"); } catch { return null; } };
let hidden = (saved() ?? (innerWidth <= 960 ? "hidden" : "shown")) === "hidden";
function showHidden() {
  panel.classList.toggle("hidden", hidden);
  toggle.textContent = hidden ? "Show timing" : "Hide";
  toggle.setAttribute("aria-expanded", hidden ? "false" : "true");
  toggle.setAttribute("aria-label", hidden ? "Show timing" : "Hide timing");
}
toggle.addEventListener("click", () => {
  hidden = !hidden;
  try { localStorage.setItem("virtual-feed-stats", hidden ? "hidden" : "shown"); } catch { /* not remembered */ }
  showHidden();
});
showHidden();

const frames = [];      // [time, duration]
const scrollWork = [];  // [time, duration]
let lastFrame = 0;
let scrollStart = 0;
let lastAction = null;
let actionStart = 0;
let watched = null;

const now = () => performance.now();
const keep = (list, t) => { while (list.length && list[0][0] < t - 2000) list.shift(); };
const stats = (list) => {
  if (!list.length) return null;
  const d = list.map(x => x[1]).sort((a, b) => a - b);
  const at = p => d[Math.min(d.length - 1, Math.floor(p * d.length))];
  return { n: d.length, med: at(0.5), p95: at(0.95), max: d[d.length - 1] };
};
const ms = v => v == null ? "–" : v < 10 ? v.toFixed(2) : v.toFixed(1);

function frame(t) {
  if (lastFrame) frames.push([t, t - lastFrame]);
  lastFrame = t;
  keep(frames, t);
  if (actionStart) {
    // The next frame after the action: rendered, so its layout and paint are in.
    const start = actionStart;
    actionStart = 0;
    setTimeout(() => { lastAction = now() - start; }, 0);
  }
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);

// Before the app's own listener (capture on the window runs first)...
addEventListener("scroll", () => { scrollStart = now(); }, { capture: true, passive: true });

// ...and after it: a listener added after the app's on the same target.
function afterAppScroll() {
  if (!scrollStart) return;
  const t = now();
  scrollWork.push([t, t - scrollStart]);
  scrollStart = 0;
}

for (const type of ["pointerdown", "keydown"]) {
  addEventListener(type, () => { actionStart = now(); }, { capture: true, passive: true });
}

function watch() {
  const list = document.querySelector("[data-virtual-list], [data-virtual-masonry]");
  if (list === watched) return list;
  watched?.removeEventListener("scroll", afterAppScroll);
  watched = list;
  frames.length = 0;
  scrollWork.length = 0;
  list?.addEventListener("scroll", afterAppScroll, { passive: true });
  // A list that scrolls with the page listens on the window: be after it there too (added again, so after the app's).
  removeEventListener("scroll", afterAppScroll);
  addEventListener("scroll", afterAppScroll, { passive: true });
  return list;
}

function line(name, numbers) {
  const label = document.createElement("b");
  label.textContent = name;
  // Lines break between figures, not in one.
  return [label, ` ${numbers.replace(/(?<!·) (?!·)/g, "\u00a0")}`];
}

// Each example page has a place of its own for the strip. It goes there before the page is first drawn: any later, it
// would push the demo down, and away from under a pointer that is about to press something.
function settle() {
  const place = document.querySelector("[data-timing]");
  if (place && panel.parentNode !== place) place.append(panel);
}
new MutationObserver(settle).observe(document.body, { childList: true, subtree: true });
settle();

function render() {
  const list = watch();
  const t = now();
  keep(frames, t);
  keep(scrollWork, t);
  const f = stats(frames);
  const s = stats(scrollWork);
  const long = frames.filter(x => x[1] > 50).length;
  const rows = list ? list.querySelectorAll("[data-index]").length : 0;
  const nodes = list ? list.getElementsByTagName("*").length : 0;
  const heap = performance.memory ? (performance.memory.usedJSHeapSize / 1048576).toFixed(1) + " MB" : "n/a";
  if (!hidden) {
    text.replaceChildren(
      ...line("frames", `${f ? (1000 / f.med).toFixed(0) : "–"} fps · median ${ms(f?.med)} · p95 ${ms(f?.p95)} · worst ${ms(f?.max)} ms · ${long} over 50 ms\n`),
      ...line("scroll", `app work median ${ms(s?.med)} · p95 ${ms(s?.p95)} · worst ${ms(s?.max)} ms (${s?.n ?? 0}) · last action ${ms(lastAction)} ms\n`),
      ...line("dom", `${rows} rows · ${nodes} nodes · ${document.getElementsByTagName("*").length} in page · heap ${heap}`));
  }
  // The panel's own text changes aren't layout the list caused: refresh it at most 4 times a second.
  setTimeout(render, 250);
}
render();
