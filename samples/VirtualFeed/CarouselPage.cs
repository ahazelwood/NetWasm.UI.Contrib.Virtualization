using System;
using System.Collections.Generic;
using System.Globalization;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NwUi.Contrib.Virtual;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>A card in the carousel: as wide as its title needs.</summary>
public sealed record Slide(int Id, string Title, int Hue);

/// <summary>
/// 10,000 cards side by side in a horizontal <see cref="VirtualList{T}"/>, each as wide as its content, with gaps.
/// Batches go in at the left or the right end, and the view holds where the user picks.
/// </summary>
public sealed class CarouselPage : Component
{
    private static readonly string[] Titles = ["Now", "Coming up next week", "Fresh", "Long reads for a quiet afternoon", "Short", "Picked for you"];

    private int nextId;

    protected override Node Build()
    {
        var slides = new Signal<IReadOnlyList<Slide>>(Generate(10_000));
        var batch = new Signal<string>("5");
        var hold = new Signal<string>("None");
        var jump = new Signal<string>("5000");
        var range = new Signal<ItemRange>(ItemRange.Empty);
        var status = new Signal<string>(string.Empty);

        VirtualList<Slide>? list = null;
        list = new VirtualList<Slide>
        {
            Items = () => slides.Value,
            Key = s => s.Id,
            Orientation = VirtualOrientation.Horizontal,
            Gap = 12,
            EstimatedSize = s => 140 + (s.Title.Length * 6),
            Overscan = 400,
            InitialViewport = 900,
            Label = "Cards",
            Row = new Slot<Slide>(Card),
            Attributes = [Class("feed carousel-list")],
            OnRangeChanged = w => range.Value = w,
        };
        _ = new Effect(() => list.AnchorMode = Demo.Mode(hold.Value));

        void Add(bool atStart)
        {
            var n = Math.Clamp(Demo.Number(batch.Value, 5), 1, 5000);
            var copy = new List<Slide>(slides.Value);
            copy.InsertRange(atStart ? 0 : copy.Count, Generate(n));
            slides.Value = copy;
            status.Value = $"added {n} at the {(atStart ? "left" : "right")} end";
        }

        return Div(
            Class("page"),
            Div(
                Class("controls"),
                Div(
                    Class("bar"),
                    Label("Batch ", Input(Class("num"), Spread(Bind(batch)))),
                    Button(Type("button"), OnClick(() => Add(atStart: true)), "Prepend"),
                    Button(Type("button"), OnClick(() => Add(atStart: false)), "Append"),
                    Demo.HoldPicker(hold, start: "the left end", end: "the right end"),
                    Label(" Go to ", Input(Class("num"), Spread(Bind(jump)))),
                    Button(
                        Type("button"),
                        OnClick(() =>
                        {
                            var i = Demo.Number(jump.Value, 0);
                            if (i >= 0 && i < list!.Count)
                            {
                                list.ScrollToIndex(i, ScrollAlign.Center);
                                status.Value = $"jumped to {i}";
                            }
                        }),
                        "Go")),
                El("output", Attr("id", "hud"), Text(() =>
                {
                    var w = range.Value;
                    return $"{slides.Value.Count} cards · rendering {w.First}–{w.Last} ({w.Count}) · {status.Value}";
                }))),
            Div(Class("row"), Style("width:100%;height:240px"), list));
    }

    private static Content Card(Slide slide) => Div(
        Class("slide"),
        Style("background:hsl(" + slide.Hue.ToString(CultureInfo.InvariantCulture) + ",60%,85%)"),
        Strong($"#{slide.Id}"),
        P(slide.Title));

    private List<Slide> Generate(int count)
    {
        var slides = new List<Slide>(count);
        for (var i = 0; i < count; i++)
        {
            var id = nextId++;
            slides.Add(new Slide(id, Titles[id % Titles.Length], id * 41 % 360));
        }

        return slides;
    }
}
