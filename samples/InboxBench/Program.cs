using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using NetWasm.UI;
using NetWasm.UI.Browser;
using NetWasm.UI.Contrib;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace InboxBench;

public static partial class Program
{
    [JSExport("start")]
    public static void Start() => BrowserApp.Start(new Bench(), "#app");
}

/// <summary>A mail as a plain record: a change is a new record.</summary>
public sealed record Mail(int Id, string From, string Subject, bool Unread, bool Starred);

/// <summary>A mail whose changing properties are signals.</summary>
public sealed partial class LiveMail
{
    public LiveMail(int id)
    {
        Id = id;
        Unread = true;
    }

    public int Id { get; }

    public string From => "Sender " + (Id % 97);

    public string Subject => "Subject of mail " + Id;

    [Reactive] public partial bool Unread { get; set; }

    [Reactive] public partial bool Starred { get; set; }
}

/// <summary>What a user does to an inbox, for each way to keep one.</summary>
internal abstract class Inbox
{
    // Each row says which drawing it is, so the test can count the rows an action drew.
    private static int drawn;

    public abstract Component Build();

    public abstract int First { get; }

    public abstract void Middle();

    public abstract void Read(int index);

    public abstract void Star(int index);

    public abstract void Delete(int index, int count);

    public abstract void Arrive(int id);

    public abstract void ReadAll();

    public static Mail NewMail(int id) => new(id, "Sender " + (id % 97), "Subject of mail " + id, true, false);

    protected static Node Row(Mail m) => Div(
        Class(m.Unread ? "mail unread" : "mail"),
        Attr("data-draw", (++drawn).ToString()),
        Span(m.Starred ? "★" : "☆"),
        Strong(m.From),
        Span(m.Subject));

    protected static Node Row(LiveMail m) => Div(
        Class(() => m.Unread ? "mail unread" : "mail"),
        Attr("data-draw", (++drawn).ToString()),
        Span(Text(() => m.Starred ? "★" : "☆")),
        Strong(m.From),
        Span(m.Subject));

    protected static VirtualList<T> List<T>(Func<IReadOnlyList<T>> items, Func<T, object> key, Func<T, Node> row) => new()
    {
        Items = items,
        Key = key,
        DefaultSize = 40,
        Row = new Slot<T>(m => row(m)),
    };
}

/// <summary>1. Records in a plain list: every change makes a new list.</summary>
internal sealed class Records : Inbox
{
    private readonly Signal<IReadOnlyList<Mail>> mails;
    private readonly VirtualList<Mail> list;

    public Records(int count)
    {
        var all = new Mail[count];
        for (var i = 0; i < count; i++)
        {
            all[i] = NewMail(i);
        }

        mails = new(all);
        list = List(() => mails.Value, m => m.Id, Row);
    }

    public override int First => list.Window.First;

    public override Component Build() => list;

    public override void Middle() => list.ScrollToIndex(list.Count / 2);

    public override void Read(int index) => Set(index, mails.Value[index] with { Unread = !mails.Value[index].Unread });

    public override void Star(int index) => Set(index, mails.Value[index] with { Starred = !mails.Value[index].Starred });

    public override void Delete(int index, int count)
    {
        var next = new List<Mail>(mails.Value);
        next.RemoveRange(index, count);
        mails.Value = next;
    }

    public override void Arrive(int id)
    {
        var next = new List<Mail>(mails.Value.Count + 1) { NewMail(id) };
        next.AddRange(mails.Value);
        mails.Value = next;
    }

    public override void ReadAll()
    {
        var next = new List<Mail>(mails.Value);
        for (var i = 0; i < next.Count; i++)
        {
            next[i] = next[i] with { Unread = !next[i].Unread };
        }

        mails.Value = next;
    }

    private void Set(int index, Mail mail)
    {
        mails.Value = new List<Mail>(mails.Value) { [index] = mail };
    }
}

/// <summary>2. Mails with reactive properties in a plain list: only adding and removing makes a new list.</summary>
internal sealed class ReactiveItems : Inbox
{
    private readonly Signal<IReadOnlyList<LiveMail>> mails;
    private readonly VirtualList<LiveMail> list;

    public ReactiveItems(int count)
    {
        var all = new LiveMail[count];
        for (var i = 0; i < count; i++)
        {
            all[i] = new LiveMail(i);
        }

        mails = new(all);
        list = List(() => mails.Value, m => m.Id, Row);
    }

    public override int First => list.Window.First;

    public override Component Build() => list;

    public override void Middle() => list.ScrollToIndex(list.Count / 2);

    public override void Read(int index) => mails.Value[index].Unread = !mails.Value[index].Unread;

    public override void Star(int index) => mails.Value[index].Starred = !mails.Value[index].Starred;

    public override void Delete(int index, int count)
    {
        var next = new List<LiveMail>(mails.Value);
        next.RemoveRange(index, count);
        mails.Value = next;
    }

    public override void Arrive(int id)
    {
        var next = new List<LiveMail>(mails.Value.Count + 1) { new LiveMail(id) };
        next.AddRange(mails.Value);
        mails.Value = next;
    }

    public override void ReadAll()
    {
        foreach (var mail in mails.Value)
        {
            mail.Unread = !mail.Unread;
        }
    }
}

#if SIGNAL_LIST
/// <summary>3. Records in a SignalList: a change replaces the record in place.</summary>
internal sealed class RecordsInSignalList : Inbox
{
    private readonly SignalList<Mail> mails = new();
    private readonly VirtualList<Mail> list;

    public RecordsInSignalList(int count)
    {
        var all = new Mail[count];
        for (var i = 0; i < count; i++)
        {
            all[i] = NewMail(i);
        }

        mails.ReplaceAll(all);
        list = List(() => mails, m => m.Id, Row);
    }

    public override int First => list.Window.First;

    public override Component Build() => list;

    public override void Middle() => list.ScrollToIndex(list.Count / 2);

    public override void Read(int index) => mails[index] = mails[index] with { Unread = !mails[index].Unread };

    public override void Star(int index) => mails[index] = mails[index] with { Starred = !mails[index].Starred };

    public override void Delete(int index, int count)
    {
        for (var i = 0; i < count; i++)
        {
            mails.RemoveAt(index);
        }
    }

    public override void Arrive(int id) => mails.Insert(0, NewMail(id));

    public override void ReadAll()
    {
        for (var i = 0; i < mails.Count; i++)
        {
            mails[i] = mails[i] with { Unread = !mails[i].Unread };
        }
    }
}

/// <summary>4. Mails with reactive properties in a SignalList.</summary>
internal sealed class ReactiveItemsInSignalList : Inbox
{
    private readonly SignalList<LiveMail> mails = new();
    private readonly VirtualList<LiveMail> list;

    public ReactiveItemsInSignalList(int count)
    {
        var all = new LiveMail[count];
        for (var i = 0; i < count; i++)
        {
            all[i] = new LiveMail(i);
        }

        mails.ReplaceAll(all);
        list = List(() => mails, m => m.Id, Row);
    }

    public override int First => list.Window.First;

    public override Component Build() => list;

    public override void Middle() => list.ScrollToIndex(list.Count / 2);

    public override void Read(int index) => mails[index].Unread = !mails[index].Unread;

    public override void Star(int index) => mails[index].Starred = !mails[index].Starred;

    public override void Delete(int index, int count)
    {
        for (var i = 0; i < count; i++)
        {
            mails.RemoveAt(index);
        }
    }

    public override void Arrive(int id) => mails.Insert(0, new LiveMail(id));

    public override void ReadAll()
    {
        foreach (var mail in mails)
        {
            mail.Unread = !mail.Unread;
        }
    }
}
#endif

public sealed class Bench : Component
{
    private readonly Signal<Component?> shown = new(null);
    private Inbox? inbox;
    private int nextId = 10_000_000;

    protected override Node Build() => Div(
        Div(
            Open("records", n => new Records(n)),
            Open("reactive-items", n => new ReactiveItems(n)),
#if SIGNAL_LIST
            Open("signal-list", n => new RecordsInSignalList(n)),
            Open("signal-list-reactive-items", n => new ReactiveItemsInSignalList(n)),
#endif
            Act("middle", b => b.Middle()),
            Act("read", b => b.Read(b.First + 5)),
            Act("star", b => b.Star(b.First + 5)),
            Act("delete", b => b.Delete(b.First + 5, 1)),
            Act("archive", b => b.Delete(b.First + 5, 20)),
            Act("arrive", b => b.Arrive(nextId++)),
            Act("read-all", b => b.ReadAll())),
        Div(Class("box"), Style("height:600px"), When(() => shown.Value is not null, () => Div(Style("height:100%"), shown.Peek()!))));

    private Node Open(string name, Func<int, Inbox> make) => Div(
        Size(name, 1_000, make),
        Size(name, 10_000, make),
        Size(name, 50_000, make));

    private Node Size(string name, int count, Func<int, Inbox> make) => Button(
        Id(name + "-" + count.ToString()),
        OnClick(() =>
        {
            inbox = make(count);
            shown.Value = inbox.Build();
        }),
        name + " " + count.ToString());

    private Node Act(string name, Action<Inbox> act) => Button(Id(name), OnClick(() => act(inbox!)), name);
}
