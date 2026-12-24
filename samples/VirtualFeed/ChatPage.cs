using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>A message in the chat.</summary>
public sealed record Message(int Id, bool Mine, string Author, string Text, int ImageHeight);

/// <summary>
/// A chat: it opens at the latest message and stays there as messages arrive (some with pictures that load late),
/// lets go when the user scrolls up, and loads older messages above without moving what is on screen.
/// </summary>
public sealed class ChatPage : Component
{
    private static readonly string[] Lines =
    [
        "Hi!", "Did you see the new build?", "Yes, the list keeps its place now.",
        "Even when pictures load above what I'm reading, nothing moves. I checked it on a slow connection and on a fast one, and with the window resized.",
        "Nice.", "Lunch?", "Sending the numbers in a minute.", "👍",
    ];

    private readonly Random random = new(3);
    private int oldest;
    private int newest;

    protected override Node Build()
    {
        var messages = new Signal<IReadOnlyList<Message>>(Older(200));
        var draft = new Signal<string>(string.Empty);
        var incoming = new Signal<bool>(false);
        var atEnd = new Signal<bool>(true);
        IDisposable? ticker = null;

        VirtualList<Message>? list = null;
        list = new VirtualList<Message>
        {
            Items = () => messages.Value,
            Key = m => m.Id,
            AnchorMode = VirtualAnchorMode.End,
            EstimatedSize = m => m.ImageHeight > 0 ? 80 + m.ImageHeight : 64,
            Label = "Chat",
            Attributes = [Class("feed chat")],
            Header = new Slot(() => Div(
                Class("feed-header"),
                Button(Type("button"), OnClick(() => messages.Value = Join(Older(50), messages.Peek())), "Load 50 older messages"))),
            Row = new Slot<Message>(m => Bubble(m)),
            OnEdgesChanged = (_, end) => atEnd.Value = end,
        };

        void Send()
        {
            if (draft.Value.Trim().Length == 0)
            {
                return;
            }

            messages.Value = Join(messages.Peek(), [new Message(++newest, true, "You", draft.Value, 0)]);
            draft.Value = string.Empty;
        }

        _ = new Effect(() =>
        {
            ticker?.Dispose();
            ticker = incoming.Value
                ? SetInterval(() => messages.Value = Join(messages.Peek(), [Next(false)]), 900)
                : null;
        });
        OnCleanup(() => ticker?.Dispose());

        return Div(
            Class("page"),
            Div(
                Class("bar"),
                Label(Input(Type("checkbox"), Spread(Bind(incoming))), " Messages keep arriving"),
                Button(Type("button"), OnClick(() => messages.Value = Join(messages.Peek(), [Next(false), Next(false), Next(false)])), "3 arrive now"),
                When(() => !atEnd.Value, () => Button(Type("button"), Class("latest"), OnClick(() => list!.ScrollToIndex(list.Count - 1, ScrollAlign.End)), "Jump to latest ↓"))),
            El("output", Attr("id", "hud"), Text(() => $"{messages.Value.Count} messages · {(atEnd.Value ? "following the latest" : "reading back")}")),
            Div(Class("row"), Style("height:65vh"), list),
            Form(
                Class("compose"),
                OnSubmit(_ => Send()),
                Input(Attr("aria-label", "Message"), Attr("placeholder", "Write a message"), Spread(Bind(draft))),
                Button(Type("submit"), "Send")));
    }

    private static IReadOnlyList<Message> Join(IReadOnlyList<Message> a, IReadOnlyList<Message> b)
    {
        var all = new List<Message>(a.Count + b.Count);
        all.AddRange(a);
        all.AddRange(b);
        return all;
    }

    private List<Message> Older(int count)
    {
        var older = new List<Message>(count);
        for (var i = 0; i < count; i++)
        {
            older.Add(Make(--oldest));
        }

        older.Reverse();
        return older;
    }

    private Message Next(bool mine) => Make(++newest) with { Mine = mine, Author = mine ? "You" : "Ada" };

    private Message Make(int id)
    {
        var mine = random.Next(3) == 0;
        return new Message(id, mine, mine ? "You" : "Ada", Lines[random.Next(Lines.Length)], random.Next(6) == 0 ? random.Next(100, 220) : 0);
    }

    private Content Bubble(Message m)
    {
        var loaded = m.ImageHeight > 0 ? new Signal<bool>(false) : null;
        if (loaded is not null)
        {
            After(500 + Math.Abs(m.Id) % 5 * 200, () => loaded.Value = true);
        }

        return Div(
            Class(m.Mine ? "bubble mine" : "bubble"),
            Small(m.Author),
            P(m.Text),
            loaded is null
                ? Spread()
                : When(() => loaded.Value, () => Div(Class("picture"), Style($"height:{m.ImageHeight}px"))));
    }
}
