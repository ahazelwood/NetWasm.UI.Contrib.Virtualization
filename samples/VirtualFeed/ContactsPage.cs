using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NwUi.Contrib.Virtual;
using static NetWasm.UI.Html;

namespace VirtualFeed;

/// <summary>A row of the contact list: a letter heading a group, or a contact.</summary>
public sealed record ContactRow(string Key, string Text, bool IsHeader);

/// <summary>
/// 5,000 contacts in groups by letter, with sticky letter headers (<see cref="VirtualList{T}.IsGroupHeader"/>). Groups
/// of new contacts go in at the top or the end, and the view holds where the user picks; the letter bar jumps to a
/// group.
/// </summary>
public sealed class ContactsPage : Component
{
    private static readonly string[] First = ["Ada", "Ben", "Cleo", "Dev", "Esme", "Femi", "Gus", "Hana", "Ivo", "Jun", "Kai", "Lena", "Milo", "Nia", "Omar", "Pia"];

    private readonly Random random = new(11);
    private int nextGroup;

    protected override Node Build()
    {
        var rows = new Signal<IReadOnlyList<ContactRow>>(Contacts(5000));
        var batch = new Signal<string>("20");
        var hold = new Signal<string>("None");
        var range = new Signal<ItemRange>(ItemRange.Empty);
        var status = new Signal<string>(string.Empty);

        VirtualList<ContactRow>? list = null;
        list = new VirtualList<ContactRow>
        {
            Items = () => rows.Value,
            Key = r => r.Key,
            IsGroupHeader = r => r.IsHeader,
            EstimatedSize = r => r.IsHeader ? 32 : 44,
            Label = "Contacts",
            Row = new Slot<ContactRow>(r => r.IsHeader ? Div(Class("letter"), r.Text) : Div(Class("contact"), r.Text)),
            Attributes = [Class("feed contacts-list")],
            OnRangeChanged = w => range.Value = w,
        };
        _ = new Effect(() => list.AnchorMode = Demo.Mode(hold.Value));

        void Add(bool atStart)
        {
            var n = Math.Clamp(Demo.Number(batch.Value, 20), 1, 2000);
            var copy = new List<ContactRow>(rows.Value);
            var group = Group("New " + (++nextGroup), n);
            copy.InsertRange(atStart ? 0 : copy.Count, group);
            rows.Value = copy;
            status.Value = $"added a group of {n} at the {(atStart ? "top" : "end")}";
        }

        var letters = new Content[26];
        for (var i = 0; i < 26; i++)
        {
            var letter = ((char)('A' + i)).ToString();
            letters[i] = Button(
                Type("button"),
                Class("letter-jump"),
                OnClick(() => status.Value = list!.ScrollToKey("h:" + letter) ? $"jumped to {letter}" : $"no {letter}"),
                letter);
        }

        return Div(
            Class("page"),
            Div(
                Class("controls"),
                Div(
                    Class("bar"),
                    Label("Group of ", Input(Class("num"), Spread(Bind(batch)))),
                    Button(Type("button"), OnClick(() => Add(atStart: true)), "Prepend"),
                    Button(Type("button"), OnClick(() => Add(atStart: false)), "Append"),
                    Demo.HoldPicker(hold)),
                Div(Class("bar letters"), Spread(letters)),
                El("output", Attr("id", "hud"), Text(() =>
                {
                    var w = range.Value;
                    return $"{rows.Value.Count} rows · rendering {w.First}–{w.Last} ({w.Count}) · {status.Value}";
                }))),
            Div(Class("row"), Style("width:28rem;height:70vh"), list));
    }

    private List<ContactRow> Contacts(int count)
    {
        var all = new List<ContactRow>(count + 26);
        for (var i = 0; i < 26; i++)
        {
            var letter = ((char)('A' + i)).ToString();
            all.Add(new ContactRow("h:" + letter, letter, true));
            var size = count / 26 + (i < count % 26 ? 1 : 0);
            for (var j = 0; j < size; j++)
            {
                all.Add(new ContactRow($"c:{letter}{j}", $"{letter}{Surname()} {First[random.Next(First.Length)]}", false));
            }
        }

        return all;
    }

    private List<ContactRow> Group(string name, int count)
    {
        var group = new List<ContactRow>(count + 1) { new("h:" + name, name, true) };
        for (var j = 0; j < count; j++)
        {
            group.Add(new ContactRow($"c:{name}:{j}", $"{name} contact {j + 1}", false));
        }

        return group;
    }

    private string Surname()
    {
        const string letters = "aeiourlnstmk";
        var chars = new char[random.Next(3, 8)];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = letters[random.Next(letters.Length)];
        }

        return new string(chars);
    }
}
