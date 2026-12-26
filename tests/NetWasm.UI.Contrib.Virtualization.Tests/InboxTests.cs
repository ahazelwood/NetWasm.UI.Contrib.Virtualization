using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

// An inbox: a long list whose items change by what the user does with them (read, star, delete) while mail arrives. Once
// with plain records, replaced when they change, and once with mails whose properties are signals. PreviewReactiveTests
// has the same with SignalList and [Reactive] classes.
public partial class InboxTests
{
    public sealed record Mail(int Id, string Subject, bool Unread = true, bool Starred = false);

    public sealed partial class LiveMail
    {
        public LiveMail(int id)
        {
            Id = id;
            Unread = true;
        }

        public int Id { get; }

        [Reactive] public partial bool Unread { get; set; }

        [Reactive] public partial bool Starred { get; set; }
    }

    internal static (TestRenderer R, TestElement Feed) Open(Component list)
    {
        var r = TestRenderer.Render(list);
        var feed = r.Find("[data-virtual-list]");
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 1000);
        return (r, feed);
    }

    [Fact]
    public void Plain_records_a_mail_that_is_read_redraws_its_row_only()
    {
        var mails = new Signal<IReadOnlyList<Mail>>(Enumerable.Range(0, 1000).Select(i => new Mail(i, "mail " + i)).ToArray());
        var drawn = new List<int>();
        var list = new VirtualList<Mail>
        {
            Items = () => mails.Value,
            Key = m => m.Id,
            EstimatedSize = _ => 100,
            Overscan = 0,
            Row = new Slot<Mail>(m =>
            {
                drawn.Add(m.Id);
                return P(Class(m.Unread ? "unread" : "read"), m.Subject);
            }),
        };
        var (r, feed) = Open(list);
        using var renderer = r;

        drawn.Clear();
        var next = mails.Value.ToArray();
        next[12] = next[12] with { Unread = false };
        mails.Value = next;
        Assert.Equal([12], drawn);
        Assert.Equal("mail 12", r.Find("p.read").Text);

        // Read out of view: nothing to draw now, and the row is right when it comes.
        drawn.Clear();
        next = mails.Value.ToArray();
        next[500] = next[500] with { Unread = false };
        mails.Value = next;
        Assert.Empty(drawn);

        // Deleted above and in view, and one arrives: what is read stays in place, and only what is new is drawn.
        mails.Value = [new Mail(5000, "new"), .. mails.Value.Where(m => m.Id is not (3 or 4 or 13))];
        Assert.Equal(900, feed.ScrollTop);
        Assert.DoesNotContain(10, drawn);
        Assert.Contains("mail 10", feed.Text);
        Assert.DoesNotContain("mail 13", feed.Text);
    }

    [Fact]
    public void Mails_with_reactive_properties_change_without_the_list_noticing()
    {
        var mails = Enumerable.Range(0, 1000).Select(i => new LiveMail(i)).ToArray();
        int reads = 0, drawn = 0;
        var list = new VirtualList<LiveMail>
        {
            Items = () =>
            {
                reads++;
                return mails;
            },
            Key = m => m.Id,
            EstimatedSize = _ => 100,
            Overscan = 0,
            Row = new Slot<LiveMail>(m =>
            {
                drawn++;
                return P(Class(() => m.Unread ? "unread" : "read"), Text(() => m.Starred ? "starred " + m.Id : "mail " + m.Id));
            }),
        };
        var (r, feed) = Open(list);
        using var renderer = r;

        (reads, drawn) = (0, 0);
        mails[12].Unread = false;
        mails[12].Starred = true;
        Assert.Equal("starred 12", r.Find("p.read").Text);

        // Out of view, where no row listens: it is right when it comes into view.
        mails[500].Starred = true;
        Assert.Equal((0, 0), (reads, drawn));
        list.ScrollToIndex(500);
        Assert.Contains("starred 500", feed.Text);
        Assert.Equal(0, reads);
    }

    [Fact]
    public void A_row_that_reads_a_reactive_property_while_it_is_made_does_not_tie_the_list_to_it()
    {
        // m.Unread is read outside a binding: at worst that row is made again, never the whole list.
        var mails = Enumerable.Range(0, 1000).Select(i => new LiveMail(i)).ToArray();
        var reads = 0;
        var drawn = new List<int>();
        var list = new VirtualList<LiveMail>
        {
            Items = () =>
            {
                reads++;
                return mails;
            },
            Key = m => m.Id,

            // Read for every item when the list changes, and tied to none.
            EstimatedSize = m => m.Starred ? 200 : 100,
            Overscan = 0,
            Row = new Slot<LiveMail>(m =>
            {
                drawn.Add(m.Id);
                return P(m.Unread ? "unread" : "read");
            }),
        };
        var (r, _) = Open(list);
        using var renderer = r;

        reads = 0;
        drawn.Clear();
        mails[12].Unread = false;
        mails[700].Starred = true;
        Assert.Equal(0, reads);
        Assert.True(drawn.Count <= 1, string.Join(",", drawn));
    }

    [Fact]
    public void A_template_binds_a_mails_reactive_properties()
    {
        var mails = Enumerable.Range(0, 1000).Select(i => new LiveMail(i)).ToArray();
        var (r, _) = Open(new InboxView { Mails = mails });
        using var renderer = r;

        mails[12].Unread = false;
        mails[12].Starred = true;
        Assert.Equal("★ mail 12", r.Find("p.read").Text);
    }
}
