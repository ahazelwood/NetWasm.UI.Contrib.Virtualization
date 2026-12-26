using System;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>What the site shows about a demo's list besides the demo: how many items it has.</summary>
public interface IDemo
{
    int Total { get; }

    Node Render();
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

    /// <summary>
    /// How many items of <paramref name="size"/> pixels a list can have. It has no limit of its own, but a browser has
    /// one for how tall an element can be. A little is kept free, for items that turn out larger than their estimate.
    /// </summary>
    public static int Most(double tallest, double size) => (int)Math.Min(tallest * 0.97 / Math.Max(1, size), 10_000_000);

    /// <summary>How many of <paramref name="wanted"/> items still fit in a list that has <paramref name="count"/>.</summary>
    public static int Fit(int count, int wanted)
    {
        var size = SiteJs.ItemSize(count);
        return Math.Clamp(wanted, 0, Math.Max(0, Most(SiteJs.Tallest(), size > 0 ? size : 300) - count));
    }

    /// <summary>What a batch did, for a status line. None fits: the list is as long as the browser allows.</summary>
    public static string Added(int count, string where) =>
        count > 0 ? $"added {Count(count)} at {where}" : "this is the most this browser can scroll";

    /// <summary>A number for a status line: 10,000.</summary>
    public static string Count(int number) => number.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The end of a status line: " · " and the text, if there is one.</summary>
    public static string Also(string text) => text.Length == 0 ? text : " · " + text;

    private static readonly string[] Sentences =
    [
        "The ferry was late again.", "We took the long way home along the river.", "Nobody had thought to bring a map.",
        "It rained until noon, and then the whole valley was bright.", "The bakery on the corner sells out before eight.",
        "Someone had left the gate open.", "I finally finished the book you gave me in spring.", "The new shelves hold twice as much.",
        "Dinner is at seven, and there is room for two more.", "We measured the garden and moved the fence by a metre.",
        "The train to the coast runs every hour.", "She fixed the clock with a paper clip.", "Both cats slept through the storm.",
        "There is a small museum behind the station that hardly anyone visits.", "The soup needs another ten minutes.",
        "We counted forty boats before the fog came in.",
    ];

    /// <summary>Made-up sentences, at least as many words as asked for.</summary>
    public static string Prose(Random random, int words)
    {
        var text = new System.Text.StringBuilder();
        for (var spaces = 0; spaces < words;)
        {
            var sentence = Sentences[random.Next(Sentences.Length)];
            text.Append(text.Length == 0 ? string.Empty : " ").Append(sentence);
            spaces += sentence.Split(' ').Length;
        }

        return text.ToString();
    }
}
