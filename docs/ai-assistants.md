# AI coding assistants

NwUi.Contrib.Virtualization is new, so AI models haven't seen it in training. Without help, an agent forgets the
component's height, passes a value where a function is needed, or writes its own scroll handler. This page shows how to give
an agent the package's docs. Use one source or combine them:

| Source | What it is | Best for |
|---|---|---|
| [Lines for `AGENTS.md`](#lines-for-your-agentsmd) | A few rules to paste into your project's `AGENTS.md` | Every project that uses the package |
| [Agent skill](#the-agent-skill) | `skills/nwui-contrib-virtualization/SKILL.md`: which option for what, the rules agents get wrong | Agents that load skills |
| [`llms.txt`](#llmstxt-and-llms-fulltxt) | An index of the docs, and all of them in one file | Chat tools, or pasting the docs into a prompt |

NetWasm.UI has the same sources for the framework itself; see its
[AI coding assistants](https://github.com/matengo/NetWasm.UI/blob/main/docs/ai-assistants.md) guide. Give an agent both.

## Lines for your `AGENTS.md`

`dotnet new netwasm-ui` creates an `AGENTS.md` that agents such as GitHub Copilot, Codex and Cursor read. Add these lines
to it when the project uses this package:

```markdown
## Long lists (NwUi.Contrib.Virtualization)

- Namespace `NetWasm.UI.Contrib`: `VirtualList<T>`, `VirtualGrid<T>`, `VirtualMasonry<T>`. In `.nwui`, name the component
  with its item type: `@using PostList = NetWasm.UI.Contrib.VirtualList<MyApp.Post>`.
- Give it a height, or `ScrollsWithPage`. No margins on rows: padding or `Gap`.
- `Items` is a function (`() => posts.Value`) and `Key` a stable ID. After changing a list in place, call `Refresh()`.
- Paged data: `ItemsProvider`. Load more: `OnNearEnd` with `HasMore`. Both retry by themselves: let the load throw.
- A chat: `AnchorMode = VirtualAnchorMode.End`. Jump after a change in `Scheduler.AfterFlush`.
- Docs: https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/llms-full.txt
```

## The agent skill

[`skills/nwui-contrib-virtualization/SKILL.md`](../skills/nwui-contrib-virtualization/SKILL.md) is the package on one page.
The agent loads it when a task involves a long list. Copy the `skills/nwui-contrib-virtualization` folder into the folder
your agent reads skills from, next to NetWasm.UI's `netwasm-ui` skill. For GitHub Copilot (CLI, coding agent, VS Code)
that is `.github/skills/`, or `~/.copilot/skills/` for every project. Copy it again when you upgrade the package.

## `llms.txt` and `llms-full.txt`

The examples site publishes two files in the [llms.txt](https://llmstxt.org) format:

- [llms.txt](https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/llms.txt): a summary, the rules, and a link to
  each document as raw Markdown.
- [llms-full.txt](https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/llms-full.txt): the README, the guide, the
  options and the skill in one file. Attach it to a chat, or give its URL to a tool that fetches documents.

Both are rebuilt with the site.

## Tips

- Name the package in the prompt ("use NwUi.Contrib.Virtualization"), or the agent may write a scroll handler of its own.
- Point the agent at the [example](https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/) closest to the task:
  each shows its source.
