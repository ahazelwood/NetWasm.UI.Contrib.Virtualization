using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>100,000 rows in a table with a sticky header; notes of different lengths make rows of different heights.</summary>
public sealed partial class TablePage : IDemo
{
    private static readonly string[] Names = ["Ada", "Grace", "Linus", "Barbara", "Ken", "Margaret", "Alan", "Frances"];

    private readonly List<Person> people = new(100_000);
    private readonly Signal<IReadOnlyList<Person>> rows = new([]);
    private readonly Signal<string> sort = new("id");
    private readonly Signal<string> hold = new("None");
    private readonly Signal<ItemRange> range = new(ItemRange.Empty);
    private int nextId;

    public int Total => rows.Value.Count;

    partial void OnInit()
    {
        var random = new Random(11);
        for (var i = 0; i < 100_000; i++)
        {
            var note = i % 9 == 0 ? "A longer note that wraps onto a second line in a narrow column, so this row is taller than most." : "Short note.";
            people.Add(new Person(i, Names[random.Next(Names.Length)], "City " + random.Next(100), random.Next(1000), note));
        }

        nextId = people.Count;
        rows.Value = people;

        // The sticky header covers the top of the view: a jump keeps that much clear.
        OnMount(() => OnResize(head, rect => list.ScrollPaddingStart = rect.Height));
    }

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

    private void SortBy(bool score)
    {
        sort.Value = score ? "score" : "id";
        var sorted = new List<Person>(people);
        if (score)
        {
            sorted.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Id.CompareTo(b.Id));
        }

        rows.Value = sorted;

        // A new order is a new list to read: start from its top, once the list has it (an index given before then would
        // be the old order's).
        Scheduler.AfterFlush(() => list.ScrollToIndex(0));
    }

    private void Add(bool atStart)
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

    private string Hud() => $"{Demo.Count(rows.Value.Count)} rows sorted by {sort.Value} · rendering {Demo.Count(range.Value.First)}–{Demo.Count(range.Value.Last)}";
}
