using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>The code of docs/reactive-lists.md: a mail as a record (see also DocsSnippets).</summary>
public class DocsPlainInbox
{
    public sealed record Mail(int Id, string Subject, bool Unread);

    private readonly Signal<IReadOnlyList<Mail>> mails = new([]);

    private void MarkRead(Mail mail)
    {
        var next = new List<Mail>(mails.Value);
        next[next.IndexOf(mail)] = mail with { Unread = false };
        mails.Value = next;
    }

    [Fact]
    public void Plain_items()
    {
        mails.Value = [new Mail(1, "One", true), new Mail(2, "Two", true)];
        using var r = TestRenderer.Render(new VirtualList<Mail>
        {
            Items = () => mails.Value,
            Key = m => m.Id,
            Row = new Slot<Mail>(m => Button(OnClick(() => MarkRead(m)), m.Unread ? "unread" : "read")),
        });
        r.Click(r.FindAll("article button")[1]);

        Assert.Equal(["unread", "read"], r.FindAll("article button").Select(b => b.Text));
    }
}

/// <summary>And a mail with a reactive property.</summary>
public partial class DocsReactiveInbox
{
    public sealed partial class Mail(int id, string subject)
    {
        public int Id => id;
        public string Subject => subject;
        [Reactive] public partial bool Unread { get; set; }
    }

    private void MarkRead(Mail mail) => mail.Unread = false;

    [Fact]
    public void Reactive_items()
    {
        IReadOnlyList<Mail> mails = [new Mail(1, "One") { Unread = true }, new Mail(2, "Two") { Unread = true }];
        using var r = TestRenderer.Render(new VirtualList<Mail>
        {
            Items = () => mails,
            Key = m => m.Id,
            Row = new Slot<Mail>(m => Button(OnClick(() => MarkRead(m)), Text(() => m.Unread ? "unread" : "read"))),
        });
        r.Click(r.FindAll("article button")[1]);

        Assert.Equal(["unread", "read"], r.FindAll("article button").Select(b => b.Text));
    }
}
