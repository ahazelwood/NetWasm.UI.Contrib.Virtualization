using System;
using System.Collections.Generic;
using System.Globalization;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NwUi.Contrib.Virtual;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>A photo: a coloured tile with a caption of one or two lines.</summary>
public sealed record Photo(int Id, string Caption, int Hue);

/// <summary>
/// 20,000 photos in a <see cref="VirtualGrid{T}"/> whose columns follow its width. Batches go in at the top or the end,
/// the view holds where the user picks, and a jump lands on a photo's line.
/// </summary>
public sealed class GridPage : Component
{
    private static readonly string[] Places = ["Harbour", "Old town", "Ridge at dawn", "Market", "Lighthouse", "Rain on the bay", "Night train"];

    private int nextId;

    protected override Node Build()
    {
        var photos = new Signal<IReadOnlyList<Photo>>(Generate(20_000));
        var batch = new Signal<string>("12");
        var hold = new Signal<string>("None");
        var jump = new Signal<string>("10000");
        var width = new Signal<string>("100%");
        var status = new Signal<string>(string.Empty);

        var grid = new VirtualGrid<Photo>
        {
            Items = () => photos.Value,
            Key = p => p.Id,
            MinColumnWidth = 160,
            Gap = 8,
            EstimatedLineSize = 190,
            Label = "Photos",
            Cell = new Slot<Photo>(Tile),
            Attributes = [Class("feed grid-list")],
        };
        _ = new Effect(() => grid.AnchorMode = Demo.Mode(hold.Value));

        void Add(bool atStart)
        {
            var n = Math.Clamp(Demo.Number(batch.Value, 12), 1, 5000);
            var copy = new List<Photo>(photos.Value);
            copy.InsertRange(atStart ? 0 : copy.Count, Generate(n));
            photos.Value = copy;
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
                            if (i >= 0 && i < photos.Value.Count)
                            {
                                grid.ScrollToIndex(i);
                                status.Value = $"jumped to {i}";
                            }
                        }),
                        "Go"),
                    Label(" Width ", Select(Spread(Bind(width)), Option("100%"), Option("40rem"), Option("24rem")))),
                El("output", Attr("id", "hud"), Text(() =>
                {
                    var w = grid.Window;
                    return $"{photos.Value.Count} photos · {grid.ColumnCount} columns · rendering {w.First}–{w.Last} ({w.Count}) · {status.Value}";
                }))),
            Div(Class("row"), Style(() => $"width:{width.Value};height:70vh"), grid));
    }

    private static Content Tile(Photo photo) => Div(
        Class("tile"),
        Div(Class("swatch"), Style("background:hsl(" + photo.Hue.ToString(CultureInfo.InvariantCulture) + ",55%,70%)")),
        Div(Class("caption"), $"#{photo.Id} · {photo.Caption}"));

    private List<Photo> Generate(int count)
    {
        var photos = new List<Photo>(count);
        for (var i = 0; i < count; i++)
        {
            var id = nextId++;
            var caption = Places[id % Places.Length] + (id % 4 == 0 ? ", seen from the hill above the water" : string.Empty);
            photos.Add(new Photo(id, caption, id * 37 % 360));
        }

        return photos;
    }
}
