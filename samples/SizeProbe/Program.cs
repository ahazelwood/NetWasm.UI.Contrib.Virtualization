using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Browser;
using NetWasm.UI.Reactive;
#if !PROBE_NONE
using NetWasm.UI.Contrib;
#endif
using static NetWasm.UI.Html;

namespace SizeProbe;

public sealed record Row(int Id, string Text);

public static partial class Program
{
    [JSExport("start")]
    public static void Start() => BrowserApp.Start(new App(), "#app");
}

#if PROBE_LISTREACTIVE
public sealed partial class LiveRow
{
    public int Id { get; init; }

    [Reactive] public partial string Text { get; set; }
}
#endif

/// <summary>A button that adds a row, and the rows: shown by the framework's own For, or by the part being measured.</summary>
public sealed class App : Component
{
    protected override Node Build()
    {
        var rows = new Signal<IReadOnlyList<Row>>(Make(100));
        return Div(
            Button(OnClick(() => rows.Value = Make(rows.Value.Count + 1)), "Add"),
            Rows(rows));
    }

    private static List<Row> Make(int count)
    {
        var rows = new List<Row>(count);
        for (var i = 0; i < count; i++)
        {
            rows.Add(new Row(i, "Row " + i));
        }

        return rows;
    }

    private static Content Item(Row row) => P(row.Text);

#if PROBE_NONE
    private static Content Rows(Signal<IReadOnlyList<Row>> rows) =>
        Div(Style("height:300px;overflow-y:auto"), new For<Row, int>(() => rows.Value, r => r.Id, r => Div(Item(r))));
#elif PROBE_LIST
    private static Content Rows(Signal<IReadOnlyList<Row>> rows) => List(rows);
#elif PROBE_LISTREACTIVE
    // The items' own properties are signals.
    private static Content Rows(Signal<IReadOnlyList<Row>> rows)
    {
        var items = new List<LiveRow>();
        foreach (var row in rows.Peek())
        {
            items.Add(new LiveRow { Id = row.Id, Text = row.Text });
        }

        return Spread(
            Button(OnClick(() => items[0].Text += "!"), "Change"),
            new VirtualList<LiveRow>
            {
                Items = () => items,
                Key = r => r.Id,
                Row = new Slot<LiveRow>(r => P(Text(() => r.Text))),
                Attributes = [Style("height:300px")],
            });
    }
#elif PROBE_LISTSIGNAL
    // The list itself is reactive (SignalList, after NetWasm.UI 0.23.0).
    private static Content Rows(Signal<IReadOnlyList<Row>> rows)
    {
        var items = new SignalList<Row>(rows.Peek());
        var list = List(rows);
        list.Items = () => items;
        return Spread(Button(OnClick(() => items.RemoveAt(0)), "Remove"), list);
    }
#elif PROBE_LISTNEAREND
    private static Content Rows(Signal<IReadOnlyList<Row>> rows)
    {
        var list = List(rows);
        list.OnNearEnd = _ => Task.CompletedTask;
        return list;
    }
#elif PROBE_LISTGROUPS
    private static Content Rows(Signal<IReadOnlyList<Row>> rows)
    {
        var list = List(rows);
        list.IsGroupHeader = r => r.Id % 10 == 0;
        return list;
    }
#elif PROBE_LISTPAGED
    private static Content Rows(Signal<IReadOnlyList<Row>> rows)
    {
        var list = List(rows);
        list.Items = null;
        list.ItemsProvider = (start, count, _) => Task.FromResult(new ItemsPage<Row>(Make(count), 1000));
        return list;
    }
#elif PROBE_GRID
    private static Content Rows(Signal<IReadOnlyList<Row>> rows) => new VirtualGrid<Row>
    {
        Items = () => rows.Value,
        Key = r => r.Id,
        Cell = new Slot<Row>(Item),
    };
#elif PROBE_MASONRY
    private static Content Rows(Signal<IReadOnlyList<Row>> rows) => new VirtualMasonry<Row>
    {
        Items = () => rows.Value,
        Key = r => r.Id,
        Item = new Slot<Row>(Item),
    };
#elif PROBE_ALL
    private static Content Rows(Signal<IReadOnlyList<Row>> rows)
    {
        var list = List(rows);
        list.OnNearEnd = _ => Task.CompletedTask;
        list.IsGroupHeader = r => r.Id % 10 == 0;
        var paged = new VirtualList<Row>
        {
            ItemsProvider = (start, count, _) => Task.FromResult(new ItemsPage<Row>(Make(count), 1000)),
            Row = new Slot<Row>(Item),
        };
        var grid = new VirtualGrid<Row> { Items = () => rows.Value, Key = r => r.Id, Cell = new Slot<Row>(Item) };
        var masonry = new VirtualMasonry<Row> { Items = () => rows.Value, Key = r => r.Id, Item = new Slot<Row>(Item) };
        return Spread(list, paged, grid, masonry);
    }
#else
#error Unknown Probe: None, List, ListReactive, ListSignal, ListNearEnd, ListGroups, ListPaged, Grid, Masonry or All.
#endif

#if !PROBE_NONE && !PROBE_LISTREACTIVE && !PROBE_GRID && !PROBE_MASONRY
    private static VirtualList<Row> List(Signal<IReadOnlyList<Row>> rows) => new()
    {
        Items = () => rows.Value,
        Key = r => r.Id,
        Row = new Slot<Row>(Item),
        Attributes = [Style("height:300px")],
    };
#endif
}
