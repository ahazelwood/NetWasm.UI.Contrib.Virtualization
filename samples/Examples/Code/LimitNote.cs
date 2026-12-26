using System;
using System.Globalization;
using Examples.Demos;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace Examples.Code;

/// <summary>
/// How many items of a demo the browser can scroll: about, in the bar above the demo, and by browser when it is opened.
/// This browser's limit is measured; the others' are what they allow at 100 % zoom.
/// </summary>
public sealed class LimitNote : Component
{
    // Chromium and WebKit count 1/64 pixels in 32 bits, Firefox 1/60 pixels in 31.
    private const double ChromiumAndSafari = 33_554_428;
    private const double Firefox = 17_895_697;

    /// <summary>The demo whose list it is about.</summary>
    public IDemo Demo { get; set; } = null!;

    /// <summary>What the items are called.</summary>
    public string Items { get; set; } = "items";

    /// <summary>The list scrolls sideways: its width has the limit.</summary>
    public bool Sideways { get; set; }

    protected override Node Build()
    {
        var limit = new Signal<(double Tallest, double Item)>((0, 0));
        var mounted = new Signal<bool>(false);
        void Measure() => limit.Value = (SiteJs.Tallest(), SiteJs.ItemSize(Demo.Total));

        // The list has its new height once the change is on the page.
        _ = new Effect(() =>
        {
            _ = Demo.Total;
            if (mounted.Value)
            {
                Scheduler.AfterFlush(Measure);
            }
        });

        string Most(double tallest) => limit.Value.Item > 0 ? About(Demos.Demo.Most(tallest, limit.Value.Item)) : "–";
        Node Row(string browser, Func<double> tallest) => Tr(
            Th(Attr("scope", "row"), browser),
            Td(Text(() => Million(tallest()))),
            Td(Text(() => Most(tallest()))));

        var note = El("details", Class("limits"),
            El("summary",
                // The width of the list, and so the height of its items, may have changed since.
                OnClick(Measure),
                Text(() => limit.Value.Item > 0 ? $"Browser limit: {Most(limit.Value.Tallest)} {Items}" : "Browser limit")),
            Div(Class("limits-panel"),
                P($"The list has no limit of its own, but it is one element, and a browser limits how {(Sideways ? "wide" : "tall")} an element can be. The buttons here stop adding when this browser's is near."),
                Table(
                    Thead(Tr(Th(Attr("scope", "col"), "Browser"), Th(Attr("scope", "col"), Sideways ? "Widest" : "Tallest"), Th(Attr("scope", "col"), "Fits here"))),
                    Tbody(
                        Row("This browser", () => limit.Value.Tallest),
                        Row("Chrome, Edge, Safari", () => ChromiumAndSafari),
                        Row("Firefox", () => Firefox))),
                P(Text(() => $"At the {limit.Value.Item.ToString("0", CultureInfo.InvariantCulture)} pixels that one of the {Items} takes here on average. {(Sideways ? "Wider" : "Taller")} ones, or a zoomed page, can mean fewer."))));

        OnMount(() =>
        {
            mounted.Value = true;
            Measure();

            // Once more when the list has measured its first items and knows its columns.
            After(500, Measure);
        });
        return note;
    }

    private static string Million(double pixels) => (pixels / 1_000_000).ToString("0.0", CultureInfo.InvariantCulture) + " million px";

    // Two digits: the average moves as items are measured.
    private static string About(int count)
    {
        var step = 1;
        while (count / step >= 100)
        {
            step *= 10;
        }

        return "about " + Demos.Demo.Count(count / step * step);
    }
}
