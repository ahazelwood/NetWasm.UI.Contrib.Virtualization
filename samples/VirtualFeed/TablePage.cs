using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NwUi.Contrib.Virtual;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>100,000 rows in a table with a sticky header; notes of different lengths make rows of different heights.</summary>
public sealed class TablePage : Component
{
    private static readonly string[] Names = ["Ada", "Grace", "Linus", "Barbara", "Ken", "Margaret", "Alan", "Frances"];

    protected override Node Build()
    {
        var random = new Random(11);
        var people = new List<Person>(100_000);
        for (var i = 0; i < 100_000; i++)
        {
            var note = i % 9 == 0 ? "A longer note that wraps onto a second line in a narrow column, so this row is taller than most." : "Short note.";
            people.Add(new Person(i, Names[random.Next(Names.Length)], "City " + random.Next(100), random.Next(1000), note));
        }

        var rows = new Signal<IReadOnlyList<Person>>(people);
        var sort = new Signal<string>("id");
        var hold = new Signal<string>("None");
        var nextId = people.Count;

        VirtualList<Person>? list = null;
        list = new VirtualList<Person>
        {
            Items = () => rows.Value,
            Key = p => p.Id,
            Layout = VirtualLayout.Table,
            DefaultSize = 34,
            Label = "People table",
            Attributes = [Class("table-list")],
            TableHeader = new Slot(() =>
            {
                // The sticky header covers the top of the view: a jump keeps that much clear (ScrollPaddingStart).
                var head = Tr(Th("#"), Th("Name"), Th("City"), Th("Score"), Th("Note"));
                OnResize(head, rect => list!.ScrollPaddingStart = rect.Height);
                return head;
            }),
            Row = new Slot<Person>(p => new Content[] { Td(p.Id.ToString()), Td(p.Name), Td(p.City), Td(p.Score.ToString()), Td(p.Note) }),
        };

        void SortBy(string by)
        {
            sort.Value = by;
            var sorted = new List<Person>(people);
            if (by == "score")
            {
                sorted.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Id.CompareTo(b.Id));
            }

            rows.Value = sorted;

            // A new order is a new list to read: start from its top, once the list has it (an index given before then
            // would be the old order's).
            Scheduler.AfterFlush(() => list!.ScrollToIndex(0));
        }

        _ = new Effect(() => list.AnchorMode = Demo.Mode(hold.Value));

        void Add(bool atStart)
        {
            var copy = new List<Person>(rows.Value);
            var added = new List<Person>(10);
            for (var i = 0; i < 10; i++)
            {
                var id = nextId++;
                added.Add(new Person(id, Names[id % Names.Length], "New city", 500, "Added just now."));
            }

            copy.InsertRange(atStart ? 0 : copy.Count, added);
            rows.Value = copy;
        }

        return Div(
            Class("page"),
            Div(
                Class("bar"),
                Button(Type("button"), OnClick(() => SortBy("id")), "Sort by #"),
                Button(Type("button"), OnClick(() => SortBy("score")), "Sort by score"),
                Button(Type("button"), OnClick(() => list!.ScrollToIndex(50_000, ScrollAlign.Center)), "Row 50,000"),
                Button(Type("button"), OnClick(() => list!.ScrollToIndex(list.Count - 1, ScrollAlign.End)), "Last row"),
                Button(Type("button"), OnClick(() => Add(atStart: true)), "Prepend 10"),
                Button(Type("button"), OnClick(() => Add(atStart: false)), "Append 10"),
                Demo.HoldPicker(hold)),
            El("output", Attr("id", "hud"), Text(() => $"{rows.Value.Count} rows sorted by {sort.Value} · rendering {list!.Window.First}–{list.Window.Last}")),
            Div(Class("row"), Style("height:70vh"), list));
    }
}
