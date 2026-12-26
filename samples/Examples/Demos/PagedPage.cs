using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>A person on the "server".</summary>
public sealed record Person(int Id, string Name, string City, int Score, string Note);

/// <summary>
/// 100,000 rows loaded a page at a time from a pretend server with a chosen delay and failure rate: placeholders while a
/// page loads, bounded retries when it fails, and Refresh after the server adds rows at the top.
/// </summary>
public sealed partial class PagedPage
{
    private static readonly string[] Names = ["Ada", "Grace", "Linus", "Barbara", "Ken", "Margaret", "Alan", "Frances", "Edsger", "Donald"];
    private static readonly string[] Cities = ["Lagos", "Lima", "Oslo", "Pune", "Quito", "Seoul", "Turin", "Ulm", "Vigo", "Xi'an"];

    private readonly Signal<string> latency = new("300");
    private readonly Signal<string> failure = new("10");
    private readonly Signal<string> jump = new("50000");
    private readonly Signal<int> requests = new(0);
    private readonly Signal<int> failures = new(0);
    private readonly Signal<ItemRange> range = new(ItemRange.Empty);

    private readonly List<Person> server = new();
    private readonly Random random = new(7);

    // Its own numbers, with a seed that doesn't fail the first pages: the demo would open on an empty box.
    private readonly Random luck = new(1);
    private int nextId;

    partial void OnInit()
    {
        for (var i = 0; i < 100_000; i++)
        {
            server.Add(NewPerson());
        }
    }

    private async Task<ItemsPage<Person>> LoadPage(int start, int count, CancellationToken ct)
    {
        requests.Value++;
        await Demo.Delay(Demo.Number(latency.Peek(), 300), ct);
        if (luck.Next(100) < Demo.Number(failure.Peek(), 0))
        {
            failures.Value++;
            throw new InvalidOperationException("The server failed this page.");
        }

        var end = Math.Min(server.Count, start + count);
        return new ItemsPage<Person>(server.GetRange(start, Math.Max(0, end - start)), server.Count);
    }

    // Rows the server added at the top: Refresh finds the row in view again (it has a Key) and keeps it there.
    private void ServerAdds()
    {
        for (var i = 0; i < 5; i++)
        {
            server.Insert(0, NewPerson());
        }

        list.Refresh();
    }

    private void Jump()
    {
        var i = Demo.Number(jump.Value, 0);
        if (i >= 0 && i < list.Count)
        {
            list.ScrollToIndex(i);
        }
    }

    private string Hud() =>
        $"{requests.Value} page requests · {failures.Value} failed (each page retries up to 3 times) · " +
        (range.Value.IsEmpty ? "waiting for the first page" : $"rendering {range.Value.First}–{range.Value.Last}");

    private Person NewPerson()
    {
        var id = nextId++;
        var words = random.Next(4, 40);
        var note = new System.Text.StringBuilder();
        for (var w = 0; w < words; w++)
        {
            note.Append(w == 0 ? string.Empty : " ").Append(w % 5 == 0 ? "notes" : w % 3 == 0 ? "about" : "this person");
        }

        return new Person(id, Names[random.Next(Names.Length)], Cities[random.Next(Cities.Length)], random.Next(1000), note.Append('.').ToString());
    }
}
