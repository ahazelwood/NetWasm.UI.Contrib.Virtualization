using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>A card in the carousel: as wide as its title needs.</summary>
public sealed record Slide(int Id, string Title, int Hue);

/// <summary>
/// 10,000 cards side by side in a horizontal <see cref="VirtualList{T}"/>, each as wide as its content, with gaps.
/// Batches go in at the left or the right end, and the view holds where the user picks.
/// </summary>
public sealed partial class CarouselPage
{
    private static readonly string[] Titles = ["Now", "Coming up next week", "Fresh", "Long reads for a quiet afternoon", "Short", "Picked for you"];

    private readonly Signal<IReadOnlyList<Slide>> slides = new([]);
    private readonly Signal<string> batch = new("5");
    private readonly Signal<string> hold = new("None");
    private readonly Signal<string> jump = new("5000");
    private readonly Signal<ItemRange> range = new(ItemRange.Empty);
    private readonly Signal<string> status = new(string.Empty);

    private int nextId;

    partial void OnInit() => slides.Value = Generate(10_000);

    private void HoldAt(VirtualAnchorMode mode)
    {
        list.AnchorMode = mode;
        if (mode != VirtualAnchorMode.None && list.Count > 0)
        {
            // AnchorMode holds a view that is at the edge; going there first is up to the app.
            var end = mode == VirtualAnchorMode.End;
            list.ScrollToIndex(end ? list.Count - 1 : 0, end ? ScrollAlign.End : ScrollAlign.Start);
        }
    }

    private void Add(bool atStart)
    {
        var n = Math.Clamp(Demo.Number(batch.Value, 5), 1, 5000);
        var copy = new List<Slide>(slides.Value);
        copy.InsertRange(atStart ? 0 : copy.Count, Generate(n));
        slides.Value = copy;
        status.Value = $"added {Demo.Count(n)} at the {(atStart ? "left" : "right")} end";
    }

    private void Jump()
    {
        var i = Demo.Number(jump.Value, 0);
        if (i >= 0 && i < list.Count)
        {
            list.ScrollToIndex(i, ScrollAlign.Center);
            status.Value = $"jumped to index {Demo.Count(i)}";
        }
    }

    private string Hud()
    {
        var w = range.Value;
        return $"{Demo.Count(slides.Value.Count)} cards · rendering {Demo.Count(w.First)}–{Demo.Count(w.Last)} ({Demo.Count(w.Count)}){Demo.Also(status.Value)}";
    }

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
