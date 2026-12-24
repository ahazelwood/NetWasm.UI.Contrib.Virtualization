// The code panel: the source of the demo on screen, its .nwui markup first and the C# beside it, so how each list is
// written and used can be read next to it.
//
// The sources are the demo's own files, published next to the page as text (VirtualFeed.csproj), so what is shown is
// what was built: nothing to keep in step by hand. Plain JavaScript, so the app's download doesn't grow with it.
// The lines of the list's tag are marked, with a button at the top to jump to it. The tag has the name that the template
// gives the list: @using PostList = NetWasm.UI.Contrib.VirtualList<VirtualFeed.Post>.

// The demo tabs (DemoApp.cs) and the files each one is built from.
const page = (name, ...parts) => [`${name}.nwui`, `${name}.cs`, ...parts];
const shared = ["DemoApp.nwui", "DemoApp.cs"];
const files = {
  "Feed": page("FeedPage", "PostCard.nwui", "HoldPicker.nwui"),
  "Page feed": page("FeedPage", "PostCard.nwui", "HoldPicker.nwui"),
  "Paged data": page("PagedPage"),
  "Infinite": page("InfinitePage"),
  "Table": page("TablePage", "HoldPicker.nwui"),
  "Chat": page("ChatPage", "ChatBubble.nwui"),
  "Inbox": page("InboxPage", "MailRow.nwui", "HoldPicker.nwui"),
  "Grid": page("GridPage", "HoldPicker.nwui"),
  "Masonry": page("MasonryPage", "PinTile.nwui", "HoldPicker.nwui"),
  "Carousel": page("CarouselPage", "HoldPicker.nwui"),
  "Contacts": page("ContactsPage", "HoldPicker.nwui"),
};

// Every file the panel may load: the names published by VirtualFeed.csproj, and nothing built from the page's URL.
const published = new Set([...Object.values(files).flat(), ...shared]);

const keywords = new Set(("abstract as async await base bool break case catch class const continue default delegate do double " +
  "else enum false finally for foreach if in int internal is new null object out override private protected public readonly " +
  "record return sealed static string struct switch this throw true try using var void when while with").split(" "));

const button = document.createElement("button");
button.type = "button";
button.className = "code-toggle";
button.textContent = "Code";
button.setAttribute("aria-expanded", "false");
button.setAttribute("aria-controls", "code-panel");

const panel = document.createElement("aside");
panel.id = "code-panel";
panel.hidden = true;
panel.setAttribute("aria-label", "Source of this demo");
const head = document.createElement("div");
head.className = "code-head";
const title = document.createElement("strong");
const picker = document.createElement("div");
picker.className = "code-files";
const close = document.createElement("button");
close.type = "button";
close.className = "code-close";
close.textContent = "Close";
head.append(title, picker, close);
const uses = document.createElement("ol");
uses.className = "code-uses";
const pre = document.createElement("pre");
pre.className = "code-text";
panel.append(head, uses, pre);
document.body.append(panel);

const cache = new Map();
async function source(name) {
  if (!published.has(name)) {
    throw new Error("not a demo file");
  }

  if (!cache.has(name)) {
    cache.set(name, fetch(`code/${name}.txt`).then(r => (r.ok ? r.text() : Promise.reject(new Error(`${r.status}`)))));
  }
  return cache.get(name);
}

function escape(text) {
  return text.replace(/[&<>]/g, c => (c === "&" ? "&amp;" : c === "<" ? "&lt;" : "&gt;"));
}

// A light tokenizer, one line at a time: comments, strings, numbers, keywords and type names, and in markup tags,
// attribute names and @directives. Enough to read by, not a parser (a string that spans lines isn't followed).
const rest = /(\b\d+(?:[._]\d+)*\b)|(\b[A-Za-z_][A-Za-z0-9_]*\b)/.source;
const csharp = new RegExp(/(\/\/.*$)|("(?:[^"\\]|\\.)*"|'(?:[^'\\]|\\.)*')/.source + "|" + rest, "g");
const markup = new RegExp(/(\/\/ .*$|@\*.*?(?:\*@|$))|("(?:[^"\\]|\\.)*")/.source + "|" + rest +
  /|(<\/?[A-Za-z][\w-]*|\/?>(?=\s*$|<))|(@[A-Za-z]+(?::[A-Za-z]+)?(?=[ =(]))/.source, "g");
function highlight(line, token) {
  const out = [];
  let last = 0;
  for (const m of line.matchAll(token)) {
    out.push(escape(line.slice(last, m.index)));
    const [text, comment, str, num, word, tag, directive] = m;
    const kind = comment ? "c" : tag ? "t" : directive ? "k" : str ? "s" : num ? "n" : keywords.has(word) ? "k" : /^[A-Z]/.test(word) ? "t" : "";
    out.push(kind ? `<span class="tok-${kind}">${escape(text)}</span>` : escape(text));
    last = m.index + text.length;
  }
  out.push(escape(line.slice(last)));
  return out.join("");
}

// The lines of a virtual list's tag, with its options and slots, up to its closing tag.
function listLines(lines) {
  const marked = new Set();
  const made = [];
  const names = new Map();
  for (let i = 0; i < lines.length; i++) {
    const named = /^@using (\w+) = NetWasm\.UI\.Contrib\.(Virtual\w+)<(?:\w+\.)*(\w+)>/.exec(lines[i]);
    if (named) {
      names.set(named[1], `${named[2]}<${named[3]}>`);
      marked.add(i);
    }

    const m = /^\s*<(\w+) /.exec(lines[i]);
    if (!m || !names.has(m[1])) continue;
    made.push({ line: i, what: names.get(m[1]) });
    for (let j = i; j < lines.length; j++) {
      marked.add(j);
      if (lines[j].includes(`</${m[1]}>`)) break;
    }
  }
  return { marked, made };
}

let shown = "";
async function show(name) {
  shown = name;
  for (const b of picker.children) b.setAttribute("aria-pressed", b.dataset.file === name ? "true" : "false");
  pre.textContent = "Loading…";
  uses.replaceChildren();
  let text;
  try {
    text = await source(name);
  } catch (e) {
    pre.textContent = `Couldn't load ${name} (${e.message}).`;
    return;
  }
  if (shown !== name) return;
  const lines = text.replace(/\r\n/g, "\n").split("\n");
  const { marked, made } = listLines(lines);
  pre.innerHTML = lines.map((l, i) =>
    `<span class="code-line${marked.has(i) ? " mark" : ""}" id="code-${i + 1}"><span class="ln">${i + 1}</span>${highlight(l, name.endsWith(".nwui") ? markup : csharp)}</span>`).join("");
  for (const use of made) {
    const item = document.createElement("li");
    const jump = document.createElement("button");
    jump.type = "button";
    jump.textContent = `${use.what} · line ${use.line + 1}`;
    jump.addEventListener("click", () => document.getElementById(`code-${use.line + 1}`)?.scrollIntoView({ block: "start", behavior: "smooth" }));
    item.append(jump);
    uses.append(item);
  }
  uses.hidden = made.length === 0;
  const first = made[0];
  if (first) document.getElementById(`code-${first.line + 1}`)?.scrollIntoView({ block: "start" });
}

function activeDemo() {
  return document.querySelector(".tab.on")?.textContent.trim() ?? "Feed"; // Also right while the menu shows instead.
}

function open() {
  const demo = activeDemo();
  const names = files[demo] ?? files.Feed;
  title.textContent = demo;
  picker.replaceChildren(...[...names, ...shared].map(name => {
    const b = document.createElement("button");
    b.type = "button";
    b.dataset.file = name;
    b.textContent = name;
    b.title = shared.includes(name) ? "The tabs and the helpers every demo shares" : "This demo";
    b.addEventListener("click", () => show(name));
    return b;
  }));
  panel.hidden = false;
  button.setAttribute("aria-expanded", "true");
  show(names[0]);
}

function hide() {
  panel.hidden = true;
  button.setAttribute("aria-expanded", "false");
}

button.addEventListener("click", () => (panel.hidden ? open() : hide()));
close.addEventListener("click", () => { hide(); button.focus(); });
document.addEventListener("keydown", e => { if (e.key === "Escape" && !panel.hidden) { hide(); button.focus(); } });

// Follow the tabs: a new demo while the panel is open shows its code.
document.addEventListener("click", e => {
  if (!panel.hidden && e.target instanceof Element && e.target.closest(".tab")) requestAnimationFrame(open);
});
document.addEventListener("input", e => {
  if (!panel.hidden && e.target instanceof Element && e.target.closest(".tab-menu")) requestAnimationFrame(open);
});

// The bar is the app's: put the button in it once it has rendered.
const place = () => {
  const bar = document.querySelector(".topbar");
  if (!bar) return false;
  bar.append(button);
  return true;
};
if (!place()) {
  const watch = new MutationObserver(() => { if (place()) watch.disconnect(); });
  watch.observe(document.body, { childList: true, subtree: true });
}
