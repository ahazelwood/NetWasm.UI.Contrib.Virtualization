using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtual.Tests;

/// <summary>The code in README.md and docs/guide.md, so that what they show compiles and renders.</summary>
public class DocsSnippets
{
    public sealed record Post(int Id, string Title, string Body);

    public sealed record Person(int Id, string Name);

    private sealed record PeoplePage(IReadOnlyList<Person> People, int Total);

    private sealed class Api
    {
        public Task<PeoplePage> GetPeople(int start, int count, CancellationToken ct) =>
            Task.FromResult(new PeoplePage(Enumerable.Range(start, count).Select(i => new Person(i, "Person " + i)).ToList(), 500));

        public Task<IReadOnlyList<Post>> More(int from, CancellationToken ct) => Task.FromException<IReadOnlyList<Post>>(new IOException());
    }

    [Fact]
    public void The_readmes_list()
    {
        var posts = new Signal<IReadOnlyList<Post>>([new Post(1, "One", "First")]);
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
        Assert.Equal("One", r.Find("article h3").Text);
    }

    [Fact]
    public void The_guides_paged_data()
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
    public void The_guides_load_more_with_its_own_error_row()
    {
        var api = new Api();
        var posts = new Signal<IReadOnlyList<Post>>([new Post(1, "One", "First")]);
        var total = new Signal<int>(10);
        using var r = TestRenderer.Render(
            new VirtualList<Post>
            {
                Items = () => posts.Value,
                MaxAttempts = 1,
                OnNearEnd = async ct => posts.Value = [.. posts.Value, .. await api.More(posts.Value.Count, ct)],
                HasMore = () => posts.Value.Count < total.Value,
                LoadError = new Slot<BoundedLoader>(loader =>
                    Div(Attr("role", "alert"), "Laden fehlgeschlagen. ", Button(OnClick(loader.Retry), "Noch einmal"))),
            });

        Assert.Equal("Noch einmal", r.Find("[role=alert] button").Text);
    }
}
