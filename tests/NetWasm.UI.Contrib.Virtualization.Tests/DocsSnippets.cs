using MyApp;
using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>
/// The C# of the documentation, compiled and rendered. DocsTests finds each sample here, so a sample that changes in one
/// place and not in the other fails.
/// </summary>
public class DocsSnippets
{
    private sealed record PeoplePage(IReadOnlyList<Person> People, int Total);

    private sealed class Api
    {
        public Task<PeoplePage> GetPeople(int start, int count, CancellationToken ct) =>
            Task.FromResult(new PeoplePage(Enumerable.Range(start, count).Select(i => new Person(i, "Person " + i)).ToList(), 500));

        public Task<IReadOnlyList<Post>> More(int from, CancellationToken ct) => Task.FromException<IReadOnlyList<Post>>(new IOException());
    }

    private static Element PostCard(Post post) => Div(Class("card"), H3(post.Title));

    private static Signal<IReadOnlyList<Post>> Posts(int count = 1) =>
        new(Enumerable.Range(0, count).Select(i => new Post(i, "Post " + i, "Text", i % 2 == 0)).ToList());

    [Fact]
    public void The_readmes_list()
    {
        var posts = Posts();
        using var r = TestRenderer.Render(
            new VirtualList<Post>
            {
                Items = () => posts.Value,
                Key = p => p.Id,
                Label = "Posts",
                Row = new Slot<Post>(p => Div(H3(p.Title), P(p.Body))),
                Attributes = [Class("feed")],
            });

        Assert.Equal("Posts", r.Find(".feed [role=feed]").GetAttribute("aria-label"));
        Assert.Equal("Post 0", r.Find("article h3").Text);
    }

    [Fact]
    public void The_templates()
    {
        using (var r = TestRenderer.Render(new DocsTemplates()))
        {
            Assert.Equal("One", r.Find(".feed article h3").Text);
        }

        var empty = new DocsGuideList();
        using (var r = TestRenderer.Render(empty))
        {
            Assert.Contains("Nothing here yet.", r.Find(".feed").Text);
            Assert.Equal(0, empty.Shown);
        }

        using (var r = TestRenderer.Render(new DocsGuideChat()))
        {
            r.Click(r.Find(".chat button"));
            Assert.Equal(["Earlier", "Hi!"], r.FindAll("article").Select(a => a.Text));
        }

        using (var r = TestRenderer.Render(new DocsGuideTable()))
        {
            Assert.Equal("Name", r.Find("thead th").Text);
            Assert.Equal("Ada", r.Find("tbody td").Text);
        }

        using (var r = TestRenderer.Render(new DocsGuideGrid()))
        {
            Assert.Equal("A lake", r.Find(".photos article img").GetAttribute("alt"));
        }
    }

    [Fact]
    public void Estimates()
    {
        var posts = Posts(3);
        using var r = TestRenderer.Render(
            new VirtualList<Post>
            {
                Items = () => posts.Value,
                Key = p => p.Id,
                EstimatedSize = p => p.HasImage ? 420 : 96,
                Row = new Slot<Post>(p => PostCard(p)),
            });

        Assert.Equal(3, r.FindAll("article .card").Count);
    }

    [Fact]
    public void Moving_the_view()
    {
        var posts = Posts(500);
        var post = posts.Value[300];
        var list = new VirtualList<Post> { Items = () => posts.Value, Key = p => p.Id, DefaultSize = 100, Row = new Slot<Post>(p => P(p.Title)) };
        using var r = TestRenderer.Render(list);
        r.SetRect(r.Find("[data-virtual-list]"), new Rect(0, 0, 400, 500));

        list.ScrollToIndex(250);
        list.ScrollToIndex(list.Count - 1, ScrollAlign.End);
        var found = list.ScrollToKey(post.Id, ScrollAlign.Center);
        Assert.True(found);

        post = new Post(1000, "Newest", "Text");
        posts.Value = [.. posts.Value, post];
        Scheduler.AfterFlush(() => list.ScrollToIndex(list.Count - 1, ScrollAlign.End));
        Assert.Equal(501, list.Count);
    }

    private sealed class Remembering(Signal<IReadOnlyList<Post>> posts) : Component
    {
        private static VirtualListState? left;

        protected override Node Build()
        {
            var list = new VirtualList<Post>
            {
                Items = () => posts.Value,
                Key = p => p.Id,
                InitialState = left,
                Row = new Slot<Post>(p => P(p.Title)),
            };
            OnCleanup(() => left = list.GetState());
            return list.Render();
        }

        public static object? TopKey => left?.TopKey;
    }

    [Fact]
    public void Going_back_to_a_list()
    {
        var posts = Posts(500);
        using (var r = TestRenderer.Render(new Remembering(posts)))
        {
            var scroller = r.Find("[data-virtual-list]");
            r.SetRect(scroller, new Rect(0, 0, 400, 500));
            r.Scroll(scroller, 0, 1200);
        }

        Assert.Equal(10, Remembering.TopKey);
        using var again = TestRenderer.Render(new Remembering(posts));
        Assert.NotEmpty(again.FindAll("article"));
    }

    [Fact]
    public void Group_headers()
    {
        var rows = new Signal<IReadOnlyList<ContactRow>>([new("h:A", "A", true), new("c:1", "Ada", false)]);
        using var r = TestRenderer.Render(
            new VirtualList<ContactRow>
            {
                Items = () => rows.Value,
                Key = r => r.Key,
                IsGroupHeader = r => r.IsHeader,
                Row = new Slot<ContactRow>(r => r.IsHeader ? H2(r.Text) : P(r.Text)),
            });

        Assert.Equal("A", r.Find("article h2").Text);
        Assert.Equal("Ada", r.Find("article p").Text);
    }

    [Fact]
    public void Paged_data()
    {
        var api = new Api();
        using var r = TestRenderer.Render(
            new VirtualList<Person>
            {
                ItemsProvider = async (start, count, ct) =>
                {
                    var page = await api.GetPeople(start, count, ct);
                    return new ItemsPage<Person>(page.People, page.Total);
                },
                PageSize = 50,
                Key = p => p.Id,
                Row = new Slot<Person>(p => Text(p.Name)),
                Placeholder = new Slot<int>(i => Text("…")),
            });

        Assert.Equal("Person 0", r.Find("article").Text);
        Assert.Equal("500", r.Find("article").GetAttribute("aria-setsize"));
    }

    [Fact]
    public void Loading_more_with_its_own_error_row()
    {
        var api = new Api();
        var posts = Posts();
        var total = new Signal<int>(10);
        using var r = TestRenderer.Render(
            new VirtualList<Post>
            {
                Items = () => posts.Value,
                OnNearEnd = async ct => posts.Value = [.. posts.Value, .. await api.More(posts.Value.Count, ct)],
                HasMore = () => posts.Value.Count < total.Value,
                LoadError = new Slot<BoundedLoader>(loader =>
                    Div(Attr("role", "alert"), "Laden fehlgeschlagen. ", Button(OnClick(loader.Retry), "Noch einmal"))),
            });

        // Three attempts: at once, after 500 ms and after another second.
        r.AdvanceTime(500);
        r.AdvanceTime(1000);
        Assert.Equal("Noch einmal", r.Find("[role=alert] button").Text);
    }

    [Fact]
    public void A_carousel()
    {
        var posts = Posts(3);
        using var r = TestRenderer.Render(
            new VirtualList<Post>
            {
                Items = () => posts.Value,
                Key = p => p.Id,
                Orientation = VirtualOrientation.Horizontal,
                Gap = 12,
                DefaultSize = 280,
                Row = new Slot<Post>(p => PostCard(p)),
            });

        Assert.Equal(3, r.FindAll("article .card").Count);
    }

    [Fact]
    public void A_masonry()
    {
        var photos = new Signal<IReadOnlyList<Photo>>([new(1, "a.jpg", "A lake", 200), new(2, "b.jpg", "A hill", 300)]);
        using var r = TestRenderer.Render(
            new VirtualMasonry<Photo>
            {
                Items = () => photos.Value,
                Key = p => p.Id,
                MinLaneWidth = 220,
                Gap = 8,
                EstimatedSize = p => p.Height,
                Item = new Slot<Photo>(p => Img(Src(p.Url), Alt(p.Caption))),
            });

        Assert.Equal(["A lake", "A hill"], r.FindAll("article img").Select(i => i.GetAttribute("alt")));
    }

    [Fact]
    public void A_test_of_a_list()
    {
        var posts = Posts(500).Value;

        using var r = TestRenderer.Render(new VirtualList<Post>
        {
            Items = () => posts,
            Key = p => p.Id,
            DefaultSize = 100,
            Overscan = 0,
            Row = new Slot<Post>(p => P(p.Title)),
        });
        var scroller = r.Find("[data-virtual-list]");
        r.SetRect(scroller, new Rect(0, 0, 400, 500));
        r.Scroll(scroller, 0, 5000);

        Assert.Equal("Post 50", r.Find("article").Text);
    }
}
