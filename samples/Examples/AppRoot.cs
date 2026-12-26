// The layout of the NetWasm.UI site (https://github.com/matengo/NetWasm.UI/tree/main/site, MIT): header, an examples
// sidebar, an overview of cards, and one page per example with its live demo next to its real source.
using System;
using Examples.Code;
using Examples.Demos;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Routing;
using static NetWasm.UI.Html;

namespace Examples;

/// <summary>The site shell: header, the examples (an overview and one page per demo) and footer.</summary>
public sealed class AppRoot : Component
{
    private const string PackageId = "NwUi.Contrib.Virtualization";
    private const string Repo = "https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization";
    private const string Docs = Repo + "/blob/main/docs/guide.md";
    private const string NuGet = "https://www.nuget.org/packages/" + PackageId;

    private sealed class Example(string slug, string title, string items, string blurb, string[] files, Func<IDemo> demo)
    {
        public string Slug { get; } = slug;
        public string Title { get; } = title;
        public string Blurb { get; } = blurb;
        public string[] Files { get; } = files;
        public Func<IDemo> Demo { get; } = demo;

        /// <summary>What its items are called.</summary>
        public string Items { get; } = items;

        /// <summary>The demo scrolls with the page, so nothing can come after it: its source goes before it.</summary>
        public bool ScrollsWithPage { get; init; }
    }

    private static readonly Example[] All =
    [
        new("feed", "Feed", "posts",
            "10,000 posts of three kinds, with pictures that arrive late. Add and remove posts anywhere, jump, expand, resize: the post you are reading stays where it is.",
            ["FeedPage.nwui", "FeedPage.cs", "PostCard.nwui", "HoldPicker.nwui", "GoTo.nwui"], () => new FeedPage()),
        new("page-feed", "Page feed", "posts",
            "The same feed scrolling with the page instead of in a box (ScrollsWithPage), with content above and below it.",
            ["FeedPage.nwui", "FeedPage.cs", "PostCard.nwui", "HoldPicker.nwui", "GoTo.nwui"], () => new FeedPage { Page = true }) { ScrollsWithPage = true },
        new("inbox", "Inbox", "mails",
            "10,000 mails, or 100,000 and more, to star, read and archive, as reactive items or as plain records. The line above the list says what each change cost.",
            ["InboxPage.nwui", "InboxPage.cs", "MailRow.nwui", "HoldPicker.nwui", "GoTo.nwui"], () => new InboxPage()),
        new("chat", "Chat", "messages",
            "Stays at the latest message as messages arrive (AnchorMode.End), lets go when you scroll up, and loads older ones above without a jump.",
            ["ChatPage.nwui", "ChatPage.cs", "ChatBubble.nwui"], () => new ChatPage()),
        new("contacts", "Contacts", "rows",
            "5,000 contacts with sticky letter headers (IsGroupHeader): the next letter slides over the last.",
            ["ContactsPage.nwui", "ContactsPage.cs", "HoldPicker.nwui"], () => new ContactsPage()),
        new("grid", "Grid", "photos",
            "20,000 photos in a VirtualGrid. The columns follow the width, and the photo at the top stays there when their number changes.",
            ["GridPage.nwui", "GridPage.cs", "HoldPicker.nwui", "GoTo.nwui"], () => new GridPage()),
        new("masonry", "Masonry", "pins",
            "Tiles of different heights, each in the shortest column of a VirtualMasonry. They grow as their pictures arrive.",
            ["MasonryPage.nwui", "MasonryPage.cs", "PinTile.nwui", "HoldPicker.nwui", "GoTo.nwui"], () => new MasonryPage()),
        new("carousel", "Carousel", "cards",
            "10,000 cards side by side (Orientation = Horizontal), each as wide as its text, with gaps.",
            ["CarouselPage.nwui", "CarouselPage.cs", "HoldPicker.nwui", "GoTo.nwui"], () => new CarouselPage()),
        new("table", "Table", "rows",
            "100,000 rows of a real table with a sticky header (Layout = Table), rows of different heights, and sorting.",
            ["TablePage.nwui", "TablePage.cs", "HoldPicker.nwui"], () => new TablePage()),
        new("paged", "Paged data", "rows",
            "100,000 rows from a slow server that sometimes fails, a page at a time (ItemsProvider): placeholders, bounded retries and Refresh.",
            ["PagedPage.nwui", "PagedPage.cs", "GoTo.nwui"], () => new PagedPage()),
        new("infinite", "Infinite", "posts",
            "Loads more as the end comes near (OnNearEnd), with bounded retries and a Retry row, until there is no more (HasMore).",
            ["InfinitePage.nwui", "InfinitePage.cs"], () => new InfinitePage()),
    ];

    protected override Node Build()
    {
        var routes = new Route[All.Length + 1];
        routes[0] = Route("/", Overview, title: PackageId + " – virtual lists, grids and masonry for NetWasm.UI");
        for (var i = 0; i < All.Length; i++)
        {
            var example = All[i];
            routes[i + 1] = Route("/" + example.Slug, () => Show(example), title: example.Title + " example – " + PackageId);
        }

        // On a phone the list of examples opens from a button that names the current one (site.css shows it there only).
        var open = new Signal<bool>(false);
        var toggle = Button(Type("button"), Class("examples-toggle"), Attr("aria-expanded", () => open.Value ? "true" : "false"),
            Attr("aria-controls", "examples-list"), OnClick(() => open.Value = !open.Value), Text(Current));

        var content = Div(Class("examples-main"), Attr("tabindex", "-1"), Routes(NotFound, routes));
        return Div(
            Class("shell"),
            // Not a link to a fragment: with a <base href> that would be the front page's.
            Button(Type("button"), Class("skip"), OnClick(() => content.Focus()), "Skip to the example"),
            Header(
                Class("site-header"),
                Div(
                    Class("container header-inner"),
                    Link("/", Class("brand"), Span(Class("brand-mark"), Attr("aria-hidden", "true"), "N"), Span("NwUi.Contrib", Span(Class("brand-dot"), ".Virtualization"))),
                    Nav(
                        Class("site-nav"),
                        Attr("aria-label", "Main"),
                        Link("/", Class("active"), "Examples"),
                        External(Docs, "Docs"),
                        NuGetLink(),
                        External(Repo, "GitHub", SiteInfo.OnNuGet ? Span(Class("version"), "v" + SiteInfo.Version) : Spread())))),
            Main(
                Class("site-main container page examples"),
                Div(
                    Class("examples-nav"),
                    P(Class("eyebrow"), "Examples"),
                    toggle,
                    Nav(
                        Id("examples-list"),
                        Class(() => open.Value ? "open" : null),
                        Attr("aria-label", "Examples"),
                        OnClick(() => open.Value = false),
                        Link("/", Class(() => Router.Current!.IsActive("/", exact: true) ? "active" : null), "Overview"),
                        Spread(NavItems()))),
                content),
            Footer(
                Class("site-footer"),
                Div(
                    Class("container footer-inner"),
                    P("This site is a NetWasm.UI app using the package. ", External(Repo + "/tree/main/samples/Examples", "View its source"), "."),
                    P(
                        Class("footer-links"),
                        External(Repo, "GitHub"),
                        NuGetLink(),
                        External(Docs, "Docs"),
                        External(Repo + "/blob/main/CHANGELOG.md", "Changelog"),
                        External(Repo + "/blob/main/docs/ai-assistants.md", "AI assistants"),
                        A(Href("llms.txt"), Attr("target", "_self"), "llms.txt"),
                        External("https://matengo.github.io/NetWasm.UI/", "NetWasm.UI"),
                        Span("MIT licensed")))));
    }

    private static string Current()
    {
        var path = Router.Current!.PathName;
        foreach (var example in All)
        {
            if (path == "/" + example.Slug)
            {
                return example.Title;
            }
        }

        return "Overview";
    }

    /// <summary>A link that leaves the site (the router ignores it) and opens in a new tab.</summary>
    private static Element External(string href, params Content[] content) =>
        A(Href(href), Attr("target", "_blank"), Attr("rel", "noopener"), Spread(content));

    // nuget.org has no page for the package before its first release.
    private static Content NuGetLink() => SiteInfo.OnNuGet ? External(NuGet, "NuGet") : Spread();

    private static Content[] NavItems()
    {
        var items = new Content[All.Length];
        for (var i = 0; i < All.Length; i++)
        {
            items[i] = NavLink("/" + All[i].Slug, "active", All[i].Title);
        }

        return items;
    }

    private static Node Overview()
    {
        var cards = new Content[All.Length];
        for (var i = 0; i < All.Length; i++)
        {
            var example = All[i];
            cards[i] = Link("/" + example.Slug, Class("example-card"), H2(example.Title), P(example.Blurb), Span(Class("feature-more"), "Try it →"));
        }

        return Div(
            Class("overview"),
            P(Class("eyebrow"), "Live examples"),
            H1("Virtual lists in NetWasm.UI ", Span(Class("grad"), "that hold still.")),
            P(Class("lead"), "Lists, grids and masonry that render only what is in view. Every example below runs in your browser, in this site's Wasm. The source shown next to it is the actual file."),
            Div(
                Class("quick-start"),
                new CodeBlock { Source = SiteInfo.OnNuGet ? "dotnet add package " + PackageId : BuildIt, Lang = "sh", Caption = SiteInfo.OnNuGet ? "Install" : "Install (not on NuGet yet)" }.Render(),
                new CodeBlock { Source = QuickStart, Lang = "nwui", Caption = "Use" }.Render()),
            Div(Class("example-grid"), Spread(cards)));
    }

    private const string BuildIt = $"""
        git clone {Repo}
        cd NetWasm.UI.Contrib.Virtualization
        dotnet pack src/NetWasm.UI.Contrib.Virtualization -c Release -o packages
        dotnet nuget add source "$PWD/packages" --name virtualization

        # then, in your app's folder
        dotnet add package {PackageId}
        """;

    private const string QuickStart = """
        @using PostList = NetWasm.UI.Contrib.VirtualList<MyApp.Post>
        <PostList class="feed" Label="Posts"
                  Items="@(() => posts.Value)"
                  Key="@(p => p.Id)">
            <template slot="Row" context="post">
                <h3>@post.Title</h3>
                <p>@post.Body</p>
            </template>
        </PostList>
        """;

    private static Node Show(Example example)
    {
        // The helpers that every demo shares come last.
        var sources = new Content[example.Files.Length + 1];
        for (var i = 0; i < sources.Length; i++)
        {
            var file = i < example.Files.Length ? example.Files[i] : "Demo.cs";
            var lang = file.EndsWith(".nwui", StringComparison.Ordinal) ? "nwui" : "cs";
            sources[i] = new SourceView { Path = "source/" + file + ".txt", Lang = lang, Caption = file }.Render();
        }

        var demo = example.Demo();
        var live = Div(
            Class("live"),
            Div(Class("live-label"), Span(Class("pulse"), Attr("aria-hidden", "true")), "Live", new LimitNote { Demo = demo, Items = example.Items, Sideways = example.Slug == "carousel" }.Render()),
            Div(Class("live-timing"), Attr("data-timing", "")),
            Div(Class("live-body"), demo.Render()));

        return Div(
            Class("example"),
            Attr("data-example", example.Slug),
            P(Class("eyebrow"), "Example"),
            H1(example.Title),
            P(Class("lead"), example.Blurb),
            example.ScrollsWithPage
                ? Div(Class("example-stack"), El("details", Class("source-fold"), El("summary", "Source"), Div(Class("sources"), Spread(sources))), live)
                : Div(Class("example-split"), live, Div(Class("sources"), Spread(sources))));
    }

    private static Node NotFound() =>
        Div(Class("not-found"), PageTitle("Not found – " + PackageId), H1("404"), P("Nothing lives at ", Html.Code(Text(() => Router.Current!.PathName)), "."), P(Link("/", "See all examples")));
}
