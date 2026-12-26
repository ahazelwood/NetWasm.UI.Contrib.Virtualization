using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>A pinned tile: a picture of some height and a note of some length.</summary>
public sealed record Pin(int Id, int PictureHeight, string Note, int Hue);

/// <summary>
/// 5,000 tiles of different heights in a <see cref="VirtualMasonry{T}"/>. Pictures arrive late, so tiles grow after
/// they render; batches go in at the top or the end, and the view holds where the user picks.
/// </summary>
public sealed partial class MasonryPage
{
    private static readonly string[] Notes =
    [
        "Light through the leaves.",
        "A door painted the colour of the sea, half open on a small courtyard.",
        "Bread.",
        "The long way round the lake, with stops for every bench and every view worth a picture on the way.",
        "Stairs.",
    ];

    private readonly Signal<IReadOnlyList<Pin>> pins = new([]);
    private readonly Signal<string> batch = new("10");
    private readonly Signal<string> hold = new("None");
    private readonly Signal<string> jump = new("2500");
    private readonly Signal<string> width = new("100%");
    private readonly Signal<string> status = new(string.Empty);

    // The list exists once the page is built: what is read from it waits for that.
    private readonly Signal<bool> ready = new(false);

    private readonly Random random = new(7);
    private int nextId;

    partial void OnInit()
    {
        pins.Value = Generate(5000);
        OnMount(() => ready.Value = true);
    }

    private void HoldAt(VirtualAnchorMode mode)
    {
        list.AnchorMode = mode;
        if (mode != VirtualAnchorMode.None && list.Count > 0)
        {
            // AnchorMode holds a view that is at the edge; going there first is up to the app.
            list.ScrollToIndex(mode == VirtualAnchorMode.End ? list.Count - 1 : 0);
        }
    }

    private void Add(bool atStart)
    {
        var n = Math.Clamp(Demo.Number(batch.Value, 10), 1, 5000);
        var copy = new List<Pin>(pins.Value);
        copy.InsertRange(atStart ? 0 : copy.Count, Generate(n));
        pins.Value = copy;
        status.Value = $"added {Demo.Count(n)} at the {(atStart ? "top" : "end")}";
    }

    private void Jump()
    {
        var i = Demo.Number(jump.Value, 0);
        if (i >= 0 && i < list.Count)
        {
            list.ScrollToIndex(i);
            status.Value = $"jumped to index {Demo.Count(i)}";
        }
    }

    private string Hud() => ready.Value
        ? $"{Demo.Count(pins.Value.Count)} pins · {list.LaneCount} lanes · rendering {Demo.Count(list.Rendered.Count)}{Demo.Also(status.Value)}"
        : string.Empty;

    private List<Pin> Generate(int count)
    {
        var pins = new List<Pin>(count);
        for (var i = 0; i < count; i++)
        {
            var id = nextId++;
            pins.Add(new Pin(id, random.Next(80, 320), Notes[random.Next(Notes.Length)], id * 53 % 360));
        }

        return pins;
    }
}
