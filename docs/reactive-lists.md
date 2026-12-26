# Reactive items, or plain ones

A list works with both, and they can be mixed: take plain items, and make reactive what changes while it is on screen.
An inbox is the example here, where mails are starred, read, archived and arrive.

## Plain items

A mail is a record, and the inbox is a signal that holds a list. A change is another record in a new list:

```csharp
public sealed record Mail(int Id, string Subject, bool Unread);

private readonly Signal<IReadOnlyList<Mail>> mails = new([]);

private void MarkRead(Mail mail)
{
    var next = new List<Mail>(mails.Value);
    next[next.IndexOf(mail)] = mail with { Unread = false };
    mails.Value = next;
}
```

The list is read again, which takes time in proportion to its items, and the row whose item is another one is drawn
again. Give the list a `Key`, so that the row keeps its place and its measured size. What was in the row is new: if one
of its buttons had the focus, the app gives it back, as the [inbox example](https://ahazelwood.github.io/NetWasm.UI.Contrib.Virtualization/inbox) does.

## Reactive items

A property that changes is a signal, with `[Reactive]`:

```csharp
public sealed partial class Mail(int id, string subject)
{
    public int Id => id;
    public string Subject => subject;
    [Reactive] public partial bool Unread { get; set; }
}

private void MarkRead(Mail mail) => mail.Unread = false;
```

What shows `Unread` updates, and nothing else runs: no row is drawn again, the list isn't read, and the focus stays. A
mail that isn't on screen costs only the write. Adding and removing mails is as with plain items.

## What each change costs

| Change | Plain items | Reactive items |
|---|---|---|
| An item on screen changes | the list is read again, 1 row is drawn | what shows the property updates |
| An item off screen changes | the list is read again | nothing |
| Every item changes | the list is read again, the rows on screen are drawn | what shows the property updates |
| Items are added or removed | the list is read again, rows that come into view are drawn | the same |

[Speed](speed.md) has the times. For a list of some hundreds of items either way is fast; reactive items pay off when
there are many items, or when a row is expensive to draw or has something to lose, such as an open menu.

## Lists that change in place

`Items` can return any `IReadOnlyList<T>`. When it is one that tells its readers about a change, such as a list built on
signals, adding, removing and replacing items updates the view with no more than that. An ordinary `List<T>` that is
changed in place tells nobody: call `Refresh()` after it.

## Good to know

- `Key`, `EstimatedSize` and `IsGroupHeader` are read when the list changes, not when a property does. An item that turns
  into a header, or gets another key, needs a new list or `Refresh()`.
- A list that says "this item changed" while the item is the same object doesn't redraw its row. Make what changes a
  reactive property, or put another item in its place.
- `ScrollToIndex` counts in the list the view has taken in. Right after a change, call it from `Scheduler.AfterFlush`.
- A filter, such as only the unread mails, reads the property of every item, so a change to any of them reads the list
  again. That is the filter's cost, not the items'.
