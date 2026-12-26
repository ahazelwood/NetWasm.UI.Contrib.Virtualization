using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Reactive.Models;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

// The package over what NetWasm.UI has after 0.23.0: SignalList, [Reactive] classes and edit models. Built only when
// NwUiVersion is a later one (see the project file); the package itself needs none of it.
[Reactive]
public partial class Mail
{
    public partial int Id { get; set; }

    public partial string Subject { get; set; }

    [Reactive(true)] public partial bool Unread { get; set; }

    public partial bool Starred { get; set; }
}

[Reactive]
public partial class Inbox
{
    public partial SignalList<Mail> Mails { get; }

    public partial bool UnreadOnly { get; set; }

    [Computed] public partial IReadOnlyList<Mail> Shown { get; }

    private IReadOnlyList<Mail> ComputeShown() => UnreadOnly ? Mails.Where(m => m.Unread).ToArray() : Mails.ToArray();
}

public sealed class MailDto
{
    public int Id { get; set; }

    public string Subject { get; set; } = "";
}

public sealed class FolderDto
{
    public string Name { get; set; } = "";

    public List<MailDto> Mails { get; set; } = [];
}

[EditModel(typeof(FolderDto))] public partial class FolderEdit;

[EditModel(typeof(MailDto))] public partial class MailEdit;

public class PreviewReactiveTests
{
    private static Mail NewMail(int id) => new() { Id = id, Subject = "mail " + id };

    private static Inbox NewInbox(int count)
    {
        var inbox = new Inbox();
        inbox.Mails.AddRange(Enumerable.Range(0, count).Select(NewMail));
        return inbox;
    }

    private static VirtualList<Mail> List(Func<IReadOnlyList<Mail>> items, List<int> drawn) => new()
    {
        Items = items,
        Key = m => m.Id,
        EstimatedSize = _ => 100,
        Overscan = 0,
        Row = new Slot<Mail>(m =>
        {
            drawn.Add(m.Id);
            return P(Class(() => m.Unread ? "unread" : "read"), Text(() => (m.Starred ? "* " : "") + m.Subject + "."));
        }),
    };

    [Fact]
    public void Every_change_to_a_signal_list_reaches_the_view_and_keeps_the_place()
    {
        var inbox = NewInbox(1000);
        var drawn = new List<int>();
        var list = List(() => inbox.Mails, drawn);
        var (r, feed) = InboxTests.Open(list);
        using var renderer = r;
        string Shown() => string.Join(" ", r.FindAll("[data-virtual-list] p").Select(p => p.Text));
        Assert.StartsWith("mail 10.", Shown());

        // Above the view: the scroll position follows, the rows stay as they are.
        drawn.Clear();
        inbox.Mails.Insert(0, NewMail(5000));
        Assert.Equal((1001, 1100.0), (list.Count, feed.ScrollTop));
        inbox.Mails.RemoveAt(0);
        inbox.Mails.RemoveAll(m => m.Id < 5);
        Assert.Equal((995, 500.0), (list.Count, feed.ScrollTop));
        Assert.StartsWith("mail 10.", Shown());
        Assert.Empty(drawn);

        // In view: one leaves, one moves down, one is replaced.
        inbox.Mails.RemoveAt(6);
        inbox.Mails.Move(6, 7);
        inbox.Mails[8] = new Mail { Id = 14, Subject = "another 14" };
        Assert.StartsWith("mail 10. mail 13. mail 12. another 14.", Shown());

        inbox.Mails.Sort((a, b) => b.Id.CompareTo(a.Id));
        Assert.Equal(994, list.Count);
        inbox.Mails.ReplaceAll([NewMail(1), NewMail(2)]);
        Assert.Equal("mail 1. mail 2.", Shown());
        inbox.Mails.Clear();
        Assert.Equal((0, ""), (list.Count, Shown()));
        inbox.Mails.Add(NewMail(3));
        Assert.Equal("mail 3.", Shown());
    }

    [Fact]
    public void Reading_and_starring_a_mail_redraws_nothing_and_does_not_reread_the_list()
    {
        var inbox = NewInbox(1000);
        var drawn = new List<int>();
        var keys = 0;
        var list = List(() => inbox.Mails, drawn);
        list.Key = m =>
        {
            keys++;
            return m.Id;
        };
        var (r, _) = InboxTests.Open(list);
        using var renderer = r;

        drawn.Clear();
        keys = 0;
        inbox.Mails[12].Unread = false;
        inbox.Mails[12].Starred = true;
        Assert.Equal("* mail 12.", r.Find("p.read").Text);
        Assert.Empty(drawn);
        Assert.Equal(0, keys);
    }

    [Fact]
    public void Several_changes_in_one_handler_take_the_list_in_once()
    {
        var inbox = NewInbox(1000);
        var keys = 0;
        var list = List(() => inbox.Mails, []);
        list.Key = m =>
        {
            keys++;
            return m.Id;
        };
        var (r, feed) = InboxTests.Open(list);
        using var renderer = r;

        keys = 0;
        Scheduler.Batch(() =>
        {
            for (var i = 0; i < 20; i++)
            {
                inbox.Mails.RemoveAt(500);
            }

            inbox.Mails.Insert(0, NewMail(5000));
            Assert.Equal(1000, list.Count);
        });
        Assert.Equal((981, 1100.0), (list.Count, feed.ScrollTop));
        Assert.InRange(keys, 981, 1100);
    }

    [Fact]
    public void A_computed_filter_over_a_reactive_model()
    {
        var inbox = NewInbox(1000);
        var list = List(() => inbox.Shown, []);
        var (r, _) = InboxTests.Open(list);
        using var renderer = r;

        inbox.UnreadOnly = true;
        Assert.Equal(1000, list.Count);
        inbox.Mails[11].Unread = false;
        Assert.Equal(999, list.Count);
        Assert.StartsWith("mail 10. mail 12.", string.Join(" ", r.FindAll("[data-virtual-list] p").Select(p => p.Text)));
        inbox.UnreadOnly = false;
        Assert.Equal(1000, list.Count);
    }

    [Fact]
    public void A_grid_over_a_signal_list()
    {
        var inbox = NewInbox(100);
        var grid = new VirtualGrid<Mail>
        {
            Items = () => inbox.Mails,
            Key = m => m.Id,
            Columns = 4,
            EstimatedLineSize = 100,
            InitialViewport = 500,
            Cell = new Slot<Mail>(m => Span(Text(() => m.Subject + "."))),
        };
        using var r = TestRenderer.Render(grid);

        inbox.Mails.Insert(0, NewMail(5000));
        inbox.Mails[1].Subject = "changed";
        Assert.StartsWith("mail 5000.changed.mail 1.", r.Find("[data-virtual-list]").Text);

        inbox.Mails.RemoveAll(x => x.Id >= 10);
        Assert.Equal(new ItemRange(0, 9), grid.Window);
        Assert.StartsWith("changed.mail 1.", r.Find("[data-virtual-list]").Text);
    }

    [Fact]
    public void A_masonry_over_a_signal_list()
    {
        var inbox = NewInbox(100);
        var masonry = new VirtualMasonry<Mail>
        {
            Items = () => inbox.Mails,
            Key = m => m.Id,
            Lanes = 3,
            InitialWidth = 600,
            InitialViewport = 500,
            DefaultSize = 100,
            Item = new Slot<Mail>(m => Span(Text(() => m.Subject + "."))),
        };
        using var r = TestRenderer.Render(masonry);

        inbox.Mails.Insert(0, NewMail(5000));
        inbox.Mails[1].Subject = "changed";
        Assert.Equal(101, masonry.Count);
        Assert.Contains("mail 5000.", r.Find("[data-virtual-masonry]").Text);
        Assert.Contains("changed.", r.Find("[data-virtual-masonry]").Text);

        inbox.Mails.RemoveAll(x => x.Id >= 10);
        Assert.Equal(10, masonry.Count);
        Assert.DoesNotContain("mail 5000.", r.Find("[data-virtual-masonry]").Text);
    }

    [Fact]
    public void The_list_of_an_edit_model_a_refresh_writes_only_what_differs()
    {
        static FolderDto Folder(string fourth) => new()
        {
            Name = "In",
            Mails = Enumerable.Range(0, 300).Select(i => new MailDto { Id = i, Subject = i == 14 ? fourth : "mail " + i }).ToList(),
        };
        var folder = FolderEdit.From(Folder("mail 14"));
        var drawn = 0;
        var list = new VirtualList<MailEdit>
        {
            Items = () => folder.Mails,
            Key = m => m.Id,
            EstimatedSize = _ => 100,
            Overscan = 0,
            Row = new Slot<MailEdit>(m =>
            {
                drawn++;
                return P(Text(() => m.Subject + "."));
            }),
        };
        var (r, feed) = InboxTests.Open(list);
        using var renderer = r;

        drawn = 0;
        folder.Apply(Folder("changed"));
        Assert.Contains("changed.", feed.Text);
        Assert.Equal(0, drawn);
        Assert.Equal(300, list.Count);
        folder.Mails.RemoveAt(0);
        Assert.Equal((299, 900.0), (list.Count, feed.ScrollTop));
    }

    [Fact]
    public void A_template_with_a_reactive_class_in_its_code()
    {
        var view = new PreviewInbox();
        var (r, feed) = InboxTests.Open(view);
        using var renderer = r;

        r.Click(r.Find("#read"));
        Assert.Equal("☆ mail 12", r.Find("p.read").Text);
        r.Click(r.Find("#delete"));
        Assert.DoesNotContain("mail 12", feed.Text);
        r.Click(r.Find("#arrive"));
        Assert.Equal(1100, feed.ScrollTop);
        Assert.StartsWith("☆ mail 10", r.Find("[data-virtual-list] p").Text);
    }
}
