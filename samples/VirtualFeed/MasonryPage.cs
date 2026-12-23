using System;
using System.Collections.Generic;
using System.Globalization;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NwUi.Contrib.Virtual;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>A pinned tile: a picture of some height and a note of some length.</summary>
public sealed record Pin(int Id, int PictureHeight, string Note, int Hue);

/// <summary>
/// 5,000 tiles of different heights in a <see cref="VirtualMasonry{T}"/>. Pictures arrive late, so tiles grow after
/// they render; batches go in at the top or the end, and the view holds where the user picks.
/// </summary>
public sealed class MasonryPage : Component
{
    private static readonly string[] Notes =
    [
        "Light through the leaves.",
        "A door painted the colour of the sea, half open on a small courtyard.",
        "Bread.",
        "The long way round the lake, with stops for every bench and every view worth a picture on the way.",
        "Stairs.",
    ];

    private readonly Random random = new(7);
    private int nextId;

    protected override Node Build()
    {
        var pins = new Signal<IReadOnlyList<Pin>>(Generate(5000));
        var batch = new Signal<string>("10");
        var hold = new Signal<string>("None");
        var jump = new Signal<string>("2500");
        var width = new Signal<string>("100%");
        var status = new Signal<string>(string.Empty);
        var rendered = new Signal<string>(string.Empty);

        var masonry = new VirtualMasonry<Pin>
        {
            Items = () => pins.Value,
            Key = p => p.Id,
            MinLaneWidth = 180,
            Gap = 10,
            EstimatedSize = p => p.PictureHeight + 60,
            Label = "Pins",
            Item = new Slot<Pin>(Tile),
            Attributes = [Class("feed masonry-list")],
        };
        _ = new Effect(() => masonry.AnchorMode = Demo.Mode(hold.Value));

        void Add(bool atStart)
        {
            var n = Math.Clamp(Demo.Number(batch.Value, 10), 1, 5000);
            var copy = new List<Pin>(pins.Value);
            copy.InsertRange(atStart ? 0 : copy.Count, Generate(n));
            pins.Value = copy;
            status.Value = $"added {n} at the {(atStart ? "top" : "end")}";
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
                    Demo.HoldPicker(hold),
                    Label(" Go to ", Input(Class("num"), Spread(Bind(jump)))),
                    Button(
                        Type("button"),
                        OnClick(() =>
                        {
                            var i = Demo.Number(jump.Value, 0);
                            if (i >= 0 && i < masonry.Count)
                            {
                                masonry.ScrollToIndex(i);
                                status.Value = $"jumped to {i}";
                            }
                        }),
                        "Go"),
                    Label(" Width ", Select(Spread(Bind(width)), Option("100%"), Option("40rem"), Option("24rem")))),
                El("output", Attr("id", "hud"), Text(() =>
                    $"{pins.Value.Count} pins · {masonry.LaneCount} lanes · rendering {masonry.Rendered.Count} · {status.Value}"))),
            Div(Class("row"), Style(() => $"width:{width.Value};height:70vh"), masonry));
    }

    private static Content Tile(Pin pin)
    {
        var loaded = new Signal<bool>(false);

        // The picture "loads" a moment later, so the tile grows after it is first measured.
        After(300 + (pin.Id % 5 * 120), () => loaded.Value = true);
        return Div(
            Class("pin"),
            When(
                () => loaded.Value,
                () => Div(Class("swatch"), Style("height:" + pin.PictureHeight.ToString(CultureInfo.InvariantCulture) + "px;background:hsl(" + pin.Hue.ToString(CultureInfo.InvariantCulture) + ",50%,72%)")),
                () => Div(Class("swatch loading"), Style("height:40px"))),
            Div(Class("caption"), $"#{pin.Id} · {pin.Note}"));
    }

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
