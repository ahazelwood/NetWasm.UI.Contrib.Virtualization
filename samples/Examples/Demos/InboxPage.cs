using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>What a row shows of a mail, whichever kind it is.</summary>
public interface IMail
{
    int Id { get; }

    string From { get; }

    string Subject { get; }

    bool Unread { get; }

    bool Starred { get; }
}

/// <summary>A plain mail: it never changes, a change is another record in a new list.</summary>
public sealed record PlainMail(int Id, string From, string Subject, bool Unread, bool Starred) : IMail;

/// <summary>A reactive mail: what shows a property updates when it is set, and the list needn't know.</summary>
public sealed partial class ReactiveMail : IMail
{
    public ReactiveMail(IMail mail)
    {
        (Id, From, Subject, Unread, Starred) = (mail.Id, mail.From, mail.Subject, mail.Unread, mail.Starred);
    }

    public int Id { get; }

    public string From { get; }

    public string Subject { get; }

    [Reactive] public partial bool Unread { get; set; }

    [Reactive] public partial bool Starred { get; set; }
}

/// <summary>An inbox kept two ways, with what each change costs: how many rows it drew, and whether the list was read again.</summary>
public sealed partial class InboxPage
{
    private static readonly string[] Senders = ["Ada", "Alan", "Barbara", "Edsger", "Grace", "Katherine", "Linus", "Margaret"];
    private static readonly string[] Subjects = ["Lunch on Friday?", "Build report", "Your invoice", "Notes from the meeting", "Photos", "Re: plans", "A question about the release"];

    private readonly Signal<IReadOnlyList<IMail>> mails = new([]);
    private readonly Signal<int> unread = new(0);
    private readonly Signal<string> kind = new("reactive");
    private readonly Signal<bool> arriving = new(false);
    private readonly Signal<string> hold = new("None");
    private readonly Signal<string> batch = new("50");
    private readonly Signal<string> jump = new("5000");
    private readonly Signal<ItemRange> range = new(ItemRange.Empty);
    private readonly Signal<string> cost = new("Star a mail, or mark it read, to see what the change costs.");
    private readonly Signal<(int Mail, string Button)?> focusOn = new(null);

    private int drawn;
    private int listReads;
    private int nextId;

    partial void OnInit()
    {
        mails.Value = Generate(10_000);
        unread.Value = mails.Value.Count;

        var first = true;
        _ = new Effect(() =>
        {
            var reactive = kind.Value == "reactive";
            if (!first)
            {
                Scheduler.Untracked(() => Convert(reactive));
            }

            first = false;
        });

        IDisposable? ticker = null;
        _ = new Effect(() =>
        {
            ticker?.Dispose();
            ticker = arriving.Value ? SetInterval(NewMail, 1500) : null;
        });
        OnCleanup(() => ticker?.Dispose());
    }

    private IReadOnlyList<IMail> ReadMails()
    {
        listReads++;
        return mails.Value;
    }

    private void Star(IMail mail) => Change("Star", () =>
    {
        if (mail is ReactiveMail live)
        {
            live.Starred = !live.Starred;
        }
        else if (mail is PlainMail plain)
        {
            Replace(plain with { Starred = !plain.Starred });
            Focus(mail.Id, "star");
        }
    });

    private void Read(IMail mail) => Change("Read", () =>
    {
        unread.Value += mail.Unread ? -1 : 1;
        if (mail is ReactiveMail live)
        {
            live.Unread = !live.Unread;
        }
        else if (mail is PlainMail plain)
        {
            Replace(plain with { Unread = !plain.Unread });
            Focus(mail.Id, "read");
        }
    });

    private void Archive(IMail mail) => Change("Archive", () =>
    {
        var index = IndexOf(mail.Id);
        if (index < 0)
        {
            return;
        }

        var next = new List<IMail>(mails.Value);
        next.RemoveAt(index);
        mails.Value = next;
        unread.Value -= mail.Unread ? 1 : 0;

        // On to the mail that takes its place, so archiving goes on from the keyboard. Once it is there: before that, the
        // browser would scroll to where it was.
        if (next.Count > 0)
        {
            var id = next[Math.Min(index, next.Count - 1)].Id;
            Scheduler.AfterFlush(() => Focus(id, "archive"));
        }
    });

    private void MarkAll(bool asUnread) => Change(asUnread ? "Mark all unread" : "Mark all read", () =>
    {
        if (kind.Value == "reactive")
        {
            foreach (var mail in mails.Value)
            {
                ((ReactiveMail)mail).Unread = asUnread;
            }
        }
        else
        {
            var next = new List<IMail>(mails.Value.Count);
            foreach (var mail in mails.Value)
            {
                next.Add(mail.Unread != asUnread ? (PlainMail)mail with { Unread = asUnread } : mail);
            }

            mails.Value = next;
        }

        unread.Value = asUnread ? mails.Value.Count : 0;
    });

    private void NewMail() => Add("New mail", true, 1);

    private void AddBatch(bool atStart) => Add(atStart ? "Prepend" : "Append", atStart, Math.Max(1, Demo.Number(batch.Value, 50)));

    // The box shows it, to add as many again.
    private void AddMany(int count)
    {
        batch.Value = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AddBatch(false);
    }

    private void Add(string name, bool atStart, int count)
    {
        var all = mails.Value;

        // The list has no limit of its own, but a browser has one for how tall an element can be. Asked only for a long
        // list, as it lays out the page: 100,000 fit in every browser.
        if ((long)all.Count + count > 100_000)
        {
            var most = (int)Math.Min(SiteJs.MostRows(".inbox"), 1_000_000) / 10_000 * 10_000;
            count = Math.Min(count, most - all.Count);
            if (count <= 0)
            {
                cost.Value = $"{Demo.Count(all.Count)} mails: the most this browser can scroll.";
                return;
            }
        }

        // The number that was added: fewer than asked for, where the limit is near.
        Change(count == 1 ? name : $"{name} {Demo.Count(count)}", () =>
        {
            var added = Generate(count);
            var next = new List<IMail>(all.Count + count);
            next.AddRange(atStart ? added : all);
            next.AddRange(atStart ? all : added);
            mails.Value = next;
            unread.Value += count;
        });
    }

    // Runs a change, and says what it cost once it is on the page.
    private void Change(string name, Action change)
    {
        drawn = listReads = 0;
        change();
        Scheduler.AfterFlush(() => cost.Value = $"{name}: rows redrawn: {drawn} · list read again: {(listReads > 0 ? "yes" : "no")}");
    }

    private void Replace(PlainMail mail)
    {
        var next = new List<IMail>(mails.Value);
        next[IndexOf(mail.Id)] = mail;
        mails.Value = next;
    }

    private void Convert(bool reactive)
    {
        var next = new List<IMail>(mails.Value.Count);
        foreach (var mail in mails.Value)
        {
            next.Add(reactive ? new ReactiveMail(mail) : new PlainMail(mail.Id, mail.From, mail.Subject, mail.Unread, mail.Starred));
        }

        mails.Value = next;
    }

    private int IndexOf(int id)
    {
        var all = mails.Value;
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    // For a button that is gone with its row; a reactive mail keeps its row, and so the focus.
    // For this update only: a row that comes into view later must not take the focus.
    private void Focus(int id, string button)
    {
        focusOn.Value = (id, button);
        After(0, () => focusOn.Value = null);
    }

    private void HoldAt(VirtualAnchorMode mode)
    {
        list.AnchorMode = mode;
        if (mode != VirtualAnchorMode.None && list.Count > 0)
        {
            // AnchorMode holds a view that is at the edge; going there first is up to the app.
            var end = mode == VirtualAnchorMode.End;
            list.ScrollToIndex(end ? list.Count - 1 : 0, end ? ScrollAlign.End : ScrollAlign.Start);
        }
    }

    private void Jump(int i) => list.ScrollToIndex(i);

    private string Hud() => $"{Demo.Count(mails.Value.Count)} mails · {Demo.Count(unread.Value)} unread · rendering {Demo.Count(range.Value.First)}–{Demo.Count(range.Value.Last)}";

    // Mails start unread, also after a reload: nothing is saved.
    private List<IMail> Generate(int count)
    {
        var reactive = kind.Peek() == "reactive";
        var added = new List<IMail>(count);
        for (var i = 0; i < count; i++)
        {
            var id = nextId++;
            var mail = new PlainMail(id, Senders[id % Senders.Length], $"{Subjects[id % Subjects.Length]} (mail {id})", Unread: true, Starred: false);
            added.Add(reactive ? new ReactiveMail(mail) : mail);
        }

        return added;
    }
}
