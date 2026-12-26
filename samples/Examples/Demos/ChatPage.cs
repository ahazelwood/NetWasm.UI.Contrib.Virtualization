using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>A message in the chat.</summary>
public sealed record Message(int Id, bool Mine, string Author, string Text, int ImageHeight);

/// <summary>
/// A chat: it opens at the latest message and stays there as messages arrive (some with pictures that load late),
/// lets go when the user scrolls up, and loads older messages above without moving what is on screen.
/// </summary>
public sealed partial class ChatPage : IDemo
{
    private static readonly string[] Lines =
    [
        "Hi!", "Did you see the new build?", "Yes, the list keeps its place now.",
        "Even when pictures load above what I'm reading, nothing moves. I checked it on a slow connection and on a fast one, and with the window resized.",
        "Nice.", "Lunch?", "Sending the numbers in a minute.", "👍",
    ];

    private readonly Signal<IReadOnlyList<Message>> messages = new([]);
    private readonly Signal<string> draft = new(string.Empty);
    private readonly Signal<bool> incoming = new(false);
    private readonly Signal<bool> atEnd = new(true);

    private readonly Random random = new(3);
    private int oldest;
    private int newest;

    public int Total => messages.Value.Count;

    partial void OnInit()
    {
        messages.Value = Older(200);
        IDisposable? ticker = null;
        _ = new Effect(() =>
        {
            ticker?.Dispose();
            ticker = incoming.Value ? SetInterval(() => Arrive(Next(false)), 900) : null;
        });
        OnCleanup(() => ticker?.Dispose());
    }

    private void Arrive(params Message[] added) => messages.Value = Join(messages.Peek(), added);

    private void ThreeArrive() => Arrive(Next(false), Next(false), Next(false));

    private void LoadOlder() => messages.Value = Join(Older(50), messages.Peek());

    private void Send()
    {
        if (draft.Value.Trim().Length == 0)
        {
            return;
        }

        Arrive(new Message(++newest, true, "You", draft.Value, 0));
        draft.Value = string.Empty;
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
}
