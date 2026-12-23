using System;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>The demos, one tab each; the timing panel (timing.mjs) watches whichever list is on screen.</summary>
public sealed class DemoApp : Component
{
    private static readonly (string Id, string Title, string About)[] Tabs =
    [
        ("feed", "Feed", "10,000 posts of three kinds in a box. Add and remove batches anywhere, jump, expand, resize, move: what you read stays still."),
        ("page", "Page feed", "The same feed scrolling with the page (ScrollsWithPage), with content above and below it."),
        ("paged", "Paged data", "100,000 rows from a slow, flaky \"server\" a page at a time (ItemsProvider): placeholders, bounded retries, Refresh."),
        ("infinite", "Infinite", "Loads more near the end (OnNearEnd) with bounded retries and a Retry row, until there is no more (HasMore)."),
        ("table", "Table", "100,000 table rows with a sticky header (Layout = Table), rows of different heights, sorting."),
        ("chat", "Chat", "Stays at the latest message (AnchorMode.End) as messages arrive, loads older ones above without a jump."),
        ("grid", "Grid", "20,000 photos in a grid (VirtualGrid): columns follow the width, the photo at the top stays there when they change."),
        ("masonry", "Masonry", "Tiles of different heights in the shortest column (VirtualMasonry), laid out again as they settle."),
        ("carousel", "Carousel", "A sideways list (Orientation = Horizontal) of cards of different widths, with gaps."),
        ("contacts", "Contacts", "5,000 contacts with sticky letter headers (IsGroupHeader): the next letter slides over the last."),
    ];

    protected override Node Build()
    {
        var tab = new Signal<string>("feed");
        // A page layout: a fixed bar with the demo picker (it stays on screen however far a demo scrolls), the demo,
        // a footer.
        return Div(
            Class("layout"),
            El(
                "header",
                Class("topbar"),
                Strong("Virtual lists"),
                Nav(
                    Class("tabs"),
                    Attr("aria-label", "Demos"),
                    Spread(Tabs.Map(t => Button(
                        Type("button"),
                        Class(() => tab.Value == t.Id ? "tab on" : "tab"),
                        Attr("aria-pressed", () => tab.Value == t.Id ? "true" : "false"),
                        OnClick(() =>
                        {
                            tab.Value = t.Id;
                            ScrollWindowTo(0, 0);
                        }),
                        t.Title))))),
            El("main", Demos(tab)),
            El(
                "footer",
                Class("site-footer"),
                "NwUi.Contrib.Virtual demos · lists, tables, grids and masonry that render only what is in view."));
    }

    private static Content Demos(Signal<string> tab) => Spread(
            P(Class("about"), Text(() => Array.Find(Tabs, t => t.Id == tab.Value).About)),
            When(() => tab.Value == "feed", () => new FeedPage().Render()),
            When(() => tab.Value == "page", () => new FeedPage(page: true).Render()),
            When(() => tab.Value == "paged", () => new PagedPage().Render()),
            When(() => tab.Value == "infinite", () => new InfinitePage().Render()),
            When(() => tab.Value == "table", () => new TablePage().Render()),
            When(() => tab.Value == "chat", () => new ChatPage().Render()),
            When(() => tab.Value == "grid", () => new GridPage().Render()),
            When(() => tab.Value == "masonry", () => new MasonryPage().Render()),
            When(() => tab.Value == "carousel", () => new CarouselPage().Render()),
            When(() => tab.Value == "contacts", () => new ContactsPage().Render()));
}

/// <summary>Helpers the demos share.</summary>
internal static class Demo
{
    /// <summary>A network round trip that takes <paramref name="milliseconds"/>, on the app's timer.</summary>
    public static Task Delay(int milliseconds, CancellationToken cancellation)
    {
        var done = new TaskCompletionSource<bool>();
        var timer = After(Math.Max(0, milliseconds), () => done.TrySetResult(true));
        cancellation.Register(() =>
        {
            timer.Dispose();
            done.TrySetCanceled();
        });
        return done.Task;
    }

    public static Content[] Map<T>(this T[] items, Func<T, Content> render)
    {
        var content = new Content[items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            content[i] = render(items[i]);
        }

        return content;
    }

    /// <summary>Where the view holds when items are added or removed: the choice every demo offers.</summary>
    public static Content HoldPicker(Signal<string> hold, string start = "the top", string end = "the bottom") => Label(
        Class("field"),
        "Hold my place at",
        Select(
            Attr("data-hold", string.Empty),
            Spread(Bind(hold)),
            Option(Attr("value", "None"), "where I'm reading"),
            Option(Attr("value", "Start"), start),
            Option(Attr("value", "End"), end)));

    public static NwUi.Contrib.Virtual.VirtualAnchorMode Mode(string value) =>
        value == "Start" ? NwUi.Contrib.Virtual.VirtualAnchorMode.Start
        : value == "End" ? NwUi.Contrib.Virtual.VirtualAnchorMode.End
        : NwUi.Contrib.Virtual.VirtualAnchorMode.None;

    public static int Number(string text, int fallback) =>
        int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : fallback;
}
