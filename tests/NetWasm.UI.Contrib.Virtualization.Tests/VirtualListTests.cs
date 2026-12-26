using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

public class VirtualListTests
{
    public sealed record Post(int Id, string Text, bool HasImage);

    private static List<Post> Posts(int count, int firstId = 0) =>
        Enumerable.Range(firstId, count).Select(i => new Post(i, "post " + i, i % 5 == 0)).ToList();

    private static VirtualList<Post> Feed(Signal<IReadOnlyList<Post>> posts, Action<VirtualList<Post>>? configure = null)
    {
        var list = new VirtualList<Post>
        {
            Items = () => posts.Value,
            Key = p => p.Id,
            EstimatedSize = _ => 100,
            Overscan = 200,
            Row = new Slot<Post>(p => P(p.Text)),
            Label = "Posts",
        };
        configure?.Invoke(list);
        return list;
    }

    private static int[] Indexes(TestRenderer r) =>
        r.FindAll("article").Select(a => int.Parse(a.GetAttribute("data-index")!)).ToArray();

    private static TestElement Scroller(TestRenderer r) => r.Find("[data-virtual-list]");

    private static TestElement Row(TestRenderer r, int index) => r.Find($"article[data-index=\"{index}\"]");

    private static double Spacer(TestRenderer r, string which)
    {
        var style = r.Find($"[data-spacer={which}]").GetAttribute("style")!;
        return double.Parse(style["height:".Length..^"px".Length], System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Renders_only_the_window_of_ten_thousand_items_as_a_feed()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(10_000));
        using var r = TestRenderer.Render(Feed(posts));

        // Before it is measured: the initial 800px viewport plus 200px overscan, at 100px per item.
        Assert.Equal(Enumerable.Range(0, 11), Indexes(r));

        var feed = Scroller(r);
        Assert.Null(feed.GetAttribute("role"));
        Assert.Equal("Posts", feed.Find("[role=feed]").GetAttribute("aria-label"));
        Assert.Equal("false", feed.Find("[role=feed]").GetAttribute("aria-busy"));
        Assert.Contains("overflow-anchor:none", feed.GetAttribute("style"));

        var first = Row(r, 0);
        Assert.Equal("1", first.GetAttribute("aria-posinset"));
        Assert.Equal("10000", first.GetAttribute("aria-setsize"));
        Assert.Equal("post 0", first.Text);

        Assert.Equal(0, Spacer(r, "top"));
        Assert.Equal((10_000 - 11) * 100, Spacer(r, "bottom"));
    }

    [Fact]
    public void Scrolling_moves_the_window_in_both_directions_and_spacers_keep_the_height()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(10_000));
        using var r = TestRenderer.Render(Feed(posts));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        Assert.Equal(Enumerable.Range(0, 8), Indexes(r));

        r.Scroll(feed, 0, 5000);
        Assert.Equal(Enumerable.Range(48, 10), Indexes(r));
        Assert.Equal(4800, Spacer(r, "top"));
        Assert.Equal(1_000_000 - 5800, Spacer(r, "bottom"));

        r.Scroll(feed, 0, 999_500);
        Assert.Equal(Enumerable.Range(9_993, 7), Indexes(r));
        Assert.Equal(0, Spacer(r, "bottom"));

        r.Scroll(feed, 0, 0);
        Assert.Equal(Enumerable.Range(0, 8), Indexes(r));
    }

    [Fact]
    public void Measured_sizes_replace_estimates_and_rows_keep_them_when_they_come_back()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(1000));
        VirtualList<Post>? list = null;
        using var r = TestRenderer.Render(Feed(posts, l => list = l));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        r.SetRect(Row(r, 2), new Rect(0, 0, 400, 420));
        Assert.Equal(420, list!.Sizes.SizeAt(2));
        Assert.Equal(100_000 + 320, list.Sizes.Total);

        // Away and back: the row is built again, its size known before it renders.
        r.Scroll(feed, 0, 50_000);
        Assert.DoesNotContain(2, Indexes(r));
        r.Scroll(feed, 0, 0);
        Assert.Contains(2, Indexes(r));
        Assert.Equal(420, list.Sizes.SizeAt(2));
    }

    [Fact]
    public void A_row_above_the_view_that_grows_scrolls_the_view_by_as_much()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(10_000));
        using var r = TestRenderer.Render(Feed(posts));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 5000);

        // Row 49 is in the overscan above the view: an image in it loads and it grows by 80px.
        r.SetRect(Row(r, 49), new Rect(0, -60, 400, 180));
        Assert.Equal(5080, feed.ScrollTop);

        // Row 50 starts at the top of the view: it is what the user reads, and it grows downwards.
        r.SetRect(Row(r, 50), new Rect(0, 20, 400, 250));
        Assert.Equal(5080, feed.ScrollTop);

        // Rows below the view never move it (55 is in the overscan under it now).
        r.SetRect(Row(r, 55), new Rect(0, 900, 400, 30));
        Assert.Equal(5080, feed.ScrollTop);
    }

    [Fact]
    public void At_the_top_nothing_is_compensated()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(100));
        using var r = TestRenderer.Render(Feed(posts));
        var feed = Scroller(r);

        r.SetRect(Row(r, 0), new Rect(0, 0, 400, 300));

        Assert.Equal(0, feed.ScrollTop);
    }

    [Fact]
    public void New_items_above_keep_the_item_at_the_top_in_place()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(1000, firstId: 100));
        using var r = TestRenderer.Render(Feed(posts));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 5030);
        var reading = Row(r, 50);

        posts.Value = [.. Posts(5, firstId: 0), .. posts.Value];

        Assert.Equal(5530, feed.ScrollTop);

        // The same row (its key stayed), now at index 55.
        Assert.Equal(reading, Row(r, 55));
        Assert.Equal("56", reading.GetAttribute("aria-posinset"));
    }

    [Fact]
    public void A_focused_row_stays_in_the_document_while_scrolled_out_and_goes_on_focusout()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(10_000));
        using var r = TestRenderer.Render(Feed(posts));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));
        r.Scroll(feed, 0, 5000);
        var focused = Row(r, 50);
        r.Focus(focused);

        r.Scroll(feed, 0, 0);

        Assert.Equal(Enumerable.Range(0, 8).Append(50), Indexes(r));
        Assert.True(focused.IsConnected);
        // Clipped to nothing at the start of the content: no room taken, and no scrollable space added either way.
        Assert.Equal(
            "position:absolute;top:0;inset-inline-start:0;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);white-space:nowrap",
            focused.GetAttribute("style"));

        // Measuring it while it is out of the flow would record a wrong size.
        r.SetRect(focused, new Rect(0, 0, 400, 5));

        r.Scroll(feed, 0, 5000);
        Assert.Null(focused.GetAttribute("style"));
        Assert.True(focused.IsConnected);

        r.Scroll(feed, 0, 0);
        r.Dispatch(focused, new DomEvent("focusout"));
        Assert.Equal(Enumerable.Range(0, 8), Indexes(r));
        Assert.False(focused.IsConnected);
    }

    [Fact]
    public void ScrollToIndex_and_ScrollToKey_land_on_the_item()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(10_000));
        VirtualList<Post>? list = null;
        using var r = TestRenderer.Render(new Lambda(() =>
        {
            list = Feed(posts);
            return Div(
                Button(Id("to-index"), OnClick(() => list.ScrollToIndex(4000))),
                Button(Id("to-key"), OnClick(() => list.ScrollToKey(7000, ScrollAlign.Center))),
                Button(Id("to-missing"), OnClick(() => Assert.False(list.ScrollToKey(-1)))),
                list);
        }));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 500));

        r.Click(r.Find("#to-index"));
        Assert.Equal(400_000, feed.ScrollTop);
        Assert.Contains(4000, Indexes(r));

        r.Click(r.Find("#to-key"));
        Assert.Equal(700_000 - 200, feed.ScrollTop);
        Assert.Equal(new ItemRange(6996, 7005), list!.Window);

        r.Click(r.Find("#to-missing"));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.ScrollToIndex(10_000));
    }

    [Fact]
    public void OnNearEnd_loads_the_next_page_once_per_approach()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(20));
        var calls = 0;
        using var r = TestRenderer.Render(Feed(posts, l => l.OnNearEnd = _ =>
        {
            calls++;
            posts.Value = [.. posts.Value, .. Posts(20, firstId: posts.Value.Count)];
            return Task.CompletedTask;
        }));
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 800));
        Assert.Equal(0, calls);
        Assert.Equal("-1", Row(r, 0).GetAttribute("aria-setsize"));

        // 2000px of items, 800px of view: within 800px of the end from 400px down.
        r.Scroll(feed, 0, 450);
        Assert.Equal(1, calls);

        r.Scroll(feed, 0, 460);
        Assert.Equal(1, calls);

        r.Scroll(feed, 0, 2500);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void OnNearEnd_that_brings_nothing_is_not_called_again_until_the_list_changes()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(5));
        var calls = 0;
        using var r = TestRenderer.Render(Feed(posts, l => l.OnNearEnd = _ => { calls++; return Task.CompletedTask; }));
        var feed = Scroller(r);

        // A short list is near its end at once.
        Assert.Equal(1, calls);
        r.Scroll(feed, 0, 10);
        r.Scroll(feed, 0, 0);
        Assert.Equal(1, calls);

        posts.Value = Posts(6);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void HasMore_false_stops_OnNearEnd_and_gives_the_size()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(5));
        var calls = 0;
        using var r = TestRenderer.Render(Feed(posts, l =>
        {
            l.OnNearEnd = _ => { calls++; return Task.CompletedTask; };
            l.HasMore = () => false;
        }));

        Assert.Equal(0, calls);
        Assert.Equal("5", Row(r, 0).GetAttribute("aria-setsize"));
    }

    [Fact]
    public void A_failing_OnNearEnd_retries_a_bounded_number_of_times_then_offers_a_retry()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(5));
        var calls = 0;
        VirtualList<Post>? list = null;
        using var r = TestRenderer.Render(Feed(posts, l =>
        {
            list = l;
            l.MaxAttempts = 3;
            l.RetryDelayMs = 1000;
            l.OnNearEnd = _ => { calls++; return Task.FromException(new HttpRequestException("503")); };
        }));
        var feed = Scroller(r);

        Assert.Equal(1, calls);
        Assert.Equal("true", feed.Find("[role=feed]").GetAttribute("aria-busy"));
        r.AdvanceTime(1000);
        r.AdvanceTime(2000);
        Assert.Equal(3, calls);
        Assert.Equal(LoadState.Failed, list!.NearEndLoader!.State);
        Assert.Equal("false", feed.Find("[role=feed]").GetAttribute("aria-busy"));

        // Bounded: neither time nor scrolling calls it again.
        r.AdvanceTime(600_000);
        r.Scroll(feed, 0, 20);
        Assert.Equal(3, calls);

        var error = r.Find("[data-load-error]");
        Assert.Equal("alert", error.GetAttribute("role"));
        r.Click(error.Find("button"));
        Assert.Equal(4, calls);
        Assert.Empty(r.FindAll("[data-load-error]"));
    }

    [Fact]
    public void A_LoadError_slot_replaces_the_default_error_row()
    {
        var posts = new Signal<IReadOnlyList<Post>>(Posts(1));
        using var r = TestRenderer.Render(Feed(posts, l =>
        {
            l.MaxAttempts = 1;
            l.OnNearEnd = _ => Task.FromException(new IOException());
            l.LoadError = new Slot<BoundedLoader>(loader => Button(Class("again"), OnClick(loader.Retry), "Again"));
        }));

        Assert.Single(r.FindAll("button.again"));
    }

    [Fact]
    public void An_ItemsProvider_loads_the_pages_of_the_window_with_placeholders_meanwhile()
    {
        var requests = new List<int>();
        ItemsProvider<Post> provider = (start, count, _) =>
        {
            requests.Add(start);
            var items = Posts(Math.Min(count, 10_000 - start), firstId: start);
            return Task.FromResult(new ItemsPage<Post>(items, 10_000));
        };
        using var r = TestRenderer.Render(new VirtualList<Post>
        {
            ItemsProvider = provider,
            PageSize = 20,
            DefaultSize = 100,
            Overscan = 200,
            Row = new Slot<Post>(p => P(p.Text)),
            Placeholder = new Slot<int>(i => Span(Class("skeleton"), "…")),
        });
        var feed = Scroller(r);
        Assert.Equal([0], requests);
        Assert.Equal("post 3", Row(r, 3).Text);
        Assert.Equal("10000", Row(r, 3).GetAttribute("aria-setsize"));

        r.Scroll(feed, 0, 500_000);
        Assert.Equal([0, 4980, 5000], requests);
        Assert.Equal("post 5000", Row(r, 5000).Text);

        // A page is asked for once.
        r.Scroll(feed, 0, 500_010);
        Assert.Equal(3, requests.Count);
    }

    [Fact]
    public void A_slow_page_shows_placeholders_with_their_estimated_height()
    {
        var pending = new TaskCompletionSource<ItemsPage<Post>>();
        var first = true;
        ItemsProvider<Post> provider = (start, count, _) =>
        {
            if (first)
            {
                first = false;
                return Task.FromResult(new ItemsPage<Post>(Posts(count, start), 1000));
            }

            return pending.Task;
        };
        using var r = TestRenderer.Render(new VirtualList<Post>
        {
            ItemsProvider = provider,
            PageSize = 10,
            DefaultSize = 80,
            Overscan = 0,
            Placeholder = new Slot<int>(i => Span(Class("skeleton"), i.ToString())),
        });
        var feed = Scroller(r);
        r.SetRect(feed, new Rect(0, 0, 400, 400));

        r.Scroll(feed, 0, 40_000);

        var placeholder = Row(r, 500);
        Assert.Equal("500", placeholder.Find(".skeleton").Text);
        Assert.Equal("height:80px", placeholder.GetAttribute("style"));
        Assert.Equal("true", feed.Find("[role=feed]").GetAttribute("aria-busy"));
    }

    [Fact]
    public void A_failing_page_is_tried_a_bounded_number_of_times()
    {
        var calls = 0;
        ItemsProvider<Post> provider = (_, _, _) => { calls++; return Task.FromException<ItemsPage<Post>>(new IOException()); };
        using var r = TestRenderer.Render(new VirtualList<Post> { ItemsProvider = provider, MaxAttempts = 2, RetryDelayMs = 10 });

        r.AdvanceTime(10_000);

        Assert.Equal(2, calls);
        Assert.Equal("false", r.Find("[role=feed]").GetAttribute("aria-busy"));
        Assert.Empty(r.FindAll("article"));
    }

    [Fact]
    public void Items_or_ItemsProvider_is_required()
    {
        Assert.Throws<InvalidOperationException>(() => TestRenderer.Render(new VirtualList<Post>()));
    }

    [Fact]
    public void Without_a_Row_slot_an_item_shows_as_text_and_is_its_own_key()
    {
        var items = new Signal<IReadOnlyList<string>>(["a", "b"]);
        using var r = TestRenderer.Render(new VirtualList<string> { Items = () => items.Value });

        Assert.Equal(["a", "b"], r.FindAll("article").Select(a => a.Text));
    }

    private sealed class Lambda(Func<Node> build) : Component
    {
        protected override Node Build() => build();
    }
}
