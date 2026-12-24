using System;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>The demos, one tab each; the timing panel (timing.mjs) watches whichever list is on screen.</summary>
public sealed partial class DemoApp
{
    private static readonly (string Id, string Title, string About)[] Tabs =
    [
        ("feed", "Feed", "10,000 posts of three kinds in a box. Add and remove batches anywhere, jump, expand, resize, move: what you read stays still."),
        ("page", "Page feed", "The same feed scrolling with the page (ScrollsWithPage), with content above and below it."),
        ("paged", "Paged data", "100,000 rows from a slow, flaky \"server\" a page at a time (ItemsProvider): placeholders, bounded retries, Refresh."),
        ("infinite", "Infinite", "Loads more near the end (OnNearEnd) with bounded retries and a Retry row, until there is no more (HasMore)."),
        ("table", "Table", "100,000 table rows with a sticky header (Layout = Table), rows of different heights, sorting."),
        ("chat", "Chat", "Stays at the latest message (AnchorMode.End) as messages arrive, loads older ones above without a jump."),
        ("inbox", "Inbox", "10,000 mails to star, read and archive, as reactive items or as plain records: the line above the list says what each change cost."),
        ("grid", "Grid", "20,000 photos in a grid (VirtualGrid): columns follow the width, the photo at the top stays there when they change."),
        ("masonry", "Masonry", "Tiles of different heights in the shortest column (VirtualMasonry), laid out again as they settle."),
        ("carousel", "Carousel", "A sideways list (Orientation = Horizontal) of cards of different widths, with gaps."),
        ("contacts", "Contacts", "5,000 contacts with sticky letter headers (IsGroupHeader): the next letter slides over the last."),
    ];

    private readonly Signal<string> tab = new("feed");

    partial void OnInit()
    {
        var first = true;
        _ = new Effect(() =>
        {
            // Another demo starts at the top of the page.
            _ = tab.Value;
            if (!first)
            {
                ScrollWindowTo(0, 0);
            }

            first = false;
        });
    }

    private string About() => Array.Find(Tabs, t => t.Id == tab.Value).About;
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

    public static VirtualAnchorMode Mode(string value) =>
        value == "Start" ? VirtualAnchorMode.Start
        : value == "End" ? VirtualAnchorMode.End
        : VirtualAnchorMode.None;

    public static int Number(string text, int fallback) =>
        int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : fallback;
}
