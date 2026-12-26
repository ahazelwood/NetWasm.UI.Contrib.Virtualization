using System.Text.RegularExpressions;
using NetWasm.UI;
using NetWasm.UI.Server;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

public class ServerRenderTests
{
    private sealed record Post(int Id, string Text);

    [Fact]
    public async Task The_server_renders_the_first_window_with_estimated_sizes()
    {
        var posts = Enumerable.Range(0, 10_000).Select(i => new Post(i, "post " + i)).ToArray();
        var nearEnd = 0;

        var result = await ServerRenderer.RenderAsync(() => new VirtualList<Post>
        {
            Items = () => posts,
            Key = p => p.Id,
            EstimatedSize = p => p.Id % 3 == 0 ? 300 : 100,
            Overscan = 200,
            InitialViewport = 800,
            Row = new Slot<Post>(p => P(p.Text)),
            OnNearEnd = _ => { nearEnd++; return Task.CompletedTask; },
        }).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(result.Rendered);
        var html = result.Html;

        // 1000px of estimates: items 0 (300), 1, 2 (100), 3 (300), 4, 5, 6 (300) end at 1300 > 1000.
        Assert.Equal(7, Regex.Matches(html, "<article").Count);
        Assert.Contains("role=\"feed\"", html);
        Assert.Contains("aria-setsize=\"-1\"", html);
        Assert.Contains("post 6", html);
        Assert.DoesNotContain("post 7<", html);

        var bottom = Regex.Match(html, "data-spacer=\"bottom\"[^>]*height:([0-9.]+)px");
        Assert.True(bottom.Success, html);
        var total = posts.Sum(p => p.Id % 3 == 0 ? 300d : 100d);
        Assert.Equal(total - 1300, double.Parse(bottom.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));

        // Loading more is the browser's job.
        Assert.Equal(0, nearEnd);
    }

    [Fact]
    public async Task A_paged_list_renders_an_empty_feed_on_the_server_and_asks_for_nothing()
    {
        var requests = 0;
        ItemsProvider<Post> provider = (_, _, _) => { requests++; return Task.FromResult(new ItemsPage<Post>([], 0)); };

        var result = await ServerRenderer.RenderAsync(() => new VirtualList<Post> { ItemsProvider = provider })
            .WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(result.Rendered);
        Assert.Contains("role=\"feed\"", result.Html);
        Assert.Equal(0, requests);
    }
}
