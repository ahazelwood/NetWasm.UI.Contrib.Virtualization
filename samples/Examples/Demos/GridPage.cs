using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>A photo: a coloured tile with a caption of one or two lines.</summary>
public sealed record Photo(int Id, string Caption, int Hue);

/// <summary>
/// 20,000 photos in a <see cref="VirtualGrid{T}"/> whose columns follow its width. Batches go in at the top or the end,
/// the view holds where the user picks, and a jump lands on a photo's line.
/// </summary>
public sealed partial class GridPage
{
    private static readonly string[] Places = ["Harbour", "Old town", "Ridge at dawn", "Market", "Lighthouse", "Rain on the bay", "Night train"];

    private readonly Signal<IReadOnlyList<Photo>> photos = new([]);
    private readonly Signal<string> batch = new("12");
    private readonly Signal<string> hold = new("None");
    private readonly Signal<string> jump = new("10000");
    private readonly Signal<string> width = new("100%");
    private readonly Signal<string> status = new(string.Empty);

    // The list exists once the page is built: what is read from it waits for that.
    private readonly Signal<bool> ready = new(false);

    private int nextId;

    partial void OnInit()
    {
        photos.Value = Generate(20_000);
        OnMount(() => ready.Value = true);
    }

    private void HoldAt(VirtualAnchorMode mode)
    {
        list.AnchorMode = mode;
        if (mode != VirtualAnchorMode.None && photos.Value.Count > 0)
        {
            // AnchorMode holds a view that is at the edge; going there first is up to the app.
            var end = mode == VirtualAnchorMode.End;
            list.ScrollToIndex(end ? photos.Value.Count - 1 : 0, end ? ScrollAlign.End : ScrollAlign.Start);
        }
    }

    private void Add(bool atStart)
    {
        var n = Math.Clamp(Demo.Number(batch.Value, 12), 1, 5000);
        var copy = new List<Photo>(photos.Value);
        copy.InsertRange(atStart ? 0 : copy.Count, Generate(n));
        photos.Value = copy;
        status.Value = $"added {Demo.Count(n)} at the {(atStart ? "top" : "end")}";
    }

    private void Jump()
    {
        var i = Demo.Number(jump.Value, 0);
        if (i >= 0 && i < photos.Value.Count)
        {
            list.ScrollToIndex(i);
            status.Value = $"jumped to index {Demo.Count(i)}";
        }
    }

    private string Hud()
    {
        if (!ready.Value)
        {
            return string.Empty;
        }

        var w = list.Window;
        return $"{Demo.Count(photos.Value.Count)} photos · {list.ColumnCount} columns · rendering {Demo.Count(w.First)}–{Demo.Count(w.Last)} ({Demo.Count(w.Count)}){Demo.Also(status.Value)}";
    }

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
