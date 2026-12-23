using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NwUi.Contrib.Virtual;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>A person on the "server".</summary>
public sealed record Person(int Id, string Name, string City, int Score, string Note);

/// <summary>
/// 100,000 rows loaded a page at a time from a pretend server with a chosen delay and failure rate: placeholders while a
/// page loads, bounded retries when it fails, and Refresh after the server adds rows at the top.
/// </summary>
public sealed class PagedPage : Component
{
    private static readonly string[] Names = ["Ada", "Grace", "Linus", "Barbara", "Ken", "Margaret", "Alan", "Frances", "Edsger", "Donald"];
    private static readonly string[] Cities = ["Lagos", "Lima", "Oslo", "Pune", "Quito", "Seoul", "Turin", "Ulm", "Vigo", "Xi'an"];

    private readonly List<Person> server = new();
    private readonly Random random = new(7);
    private int nextId;

    protected override Node Build()
    {
        for (var i = 0; i < 100_000; i++)
        {
            server.Add(NewPerson());
        }

        var latency = new Signal<string>("300");
        var failure = new Signal<string>("10");
        var jump = new Signal<string>("50000");
        var requests = new Signal<int>(0);
        var failures = new Signal<int>(0);

        VirtualList<Person>? list = null;
        list = new VirtualList<Person>
        {
            ItemsProvider = async (start, count, ct) =>
            {
                requests.Value++;
                await Demo.Delay(Demo.Number(latency.Peek(), 300), ct);
                if (random.Next(100) < Demo.Number(failure.Peek(), 0))
                {
                    failures.Value++;
                    throw new InvalidOperationException("The server failed this page.");
                }

                var end = Math.Min(server.Count, start + count);
                return new ItemsPage<Person>(server.GetRange(start, Math.Max(0, end - start)), server.Count);
            },
            PageSize = 50,
            Key = p => p.Id,
            DefaultSize = 64,
            Label = "People",
            Attributes = [Class("feed paged")],
            Row = new Slot<Person>(p => Div(
                Class("person"),
                Strong($"#{p.Id} {p.Name}"),
                Span(Class("city"), $" · {p.City} · score {p.Score}"),
                P(p.Note))),
            Placeholder = new Slot<int>(i => Div(Class("person placeholder"), $"Loading row {i}…")),
            EmptyContent = new Slot(() => P(Class("empty"), "The server has no rows.")),
        };

        return Div(
            Class("page"),
            Div(
                Class("bar"),
                Label("Delay ", Select(Spread(Bind(latency)), Option("0"), Option("300"), Option("1000"), Option("3000")), " ms"),
                Label(" Failures ", Select(Spread(Bind(failure)), Option("0"), Option("10"), Option("50"), Option("100")), " %"),
                Button(Type("button"), OnClick(() =>
                {
                    // Rows the server added at the top: Refresh finds the row in view again (it has a Key) and keeps it there.
                    for (var i = 0; i < 5; i++)
                    {
                        server.Insert(0, NewPerson());
                    }

                    list!.Refresh();
                }), "Server adds 5 at the top + Refresh"),
                Label(" Go to ", Input(Class("num"), Spread(Bind(jump)))),
                Button(Type("button"), OnClick(() =>
                {
                    var i = Demo.Number(jump.Value, 0);
                    if (i >= 0 && i < list!.Count)
                    {
                        list.ScrollToIndex(i);
                    }
                }), "Go")),
            Output(Text(() => $"{requests.Value} page requests · {failures.Value} failed (each page retries up to 3 times) · rendering {list!.Window.First}–{list.Window.Last}")),
            Div(Class("row"), Style("height:70vh"), list));
    }

    private static Element Output(params Content[] content) => El("output", Attr("id", "hud"), Spread(content));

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
