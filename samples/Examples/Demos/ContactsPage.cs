using System;
using System.Collections.Generic;
using System.Linq;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Contrib;
using static NetWasm.UI.Html;

namespace Examples.Demos;

/// <summary>A row of the contact list: a letter heading a group, or a contact.</summary>
public sealed record ContactRow(string Key, string Text, bool IsHeader);

/// <summary>
/// 5,000 contacts in groups by letter, with sticky letter headers (<see cref="VirtualList{T}.IsGroupHeader"/>). Groups
/// of new contacts go in at the top or the end, and the view holds where the user picks; the letter bar jumps to a
/// group.
/// </summary>
public sealed partial class ContactsPage : IDemo
{
    private static readonly string[] First = ["Ada", "Ben", "Cleo", "Dev", "Esme", "Femi", "Gus", "Hana", "Ivo", "Jun", "Kai", "Lena", "Milo", "Nia", "Omar", "Pia"];

    private static readonly string[] Letters = Enumerable.Range('A', 26).Select(c => ((char)c).ToString()).ToArray();

    private readonly Signal<IReadOnlyList<ContactRow>> rows = new([]);
    private readonly Signal<string> batch = new("20");
    private readonly Signal<string> hold = new("None");
    private readonly Signal<ItemRange> range = new(ItemRange.Empty);
    private readonly Signal<string> status = new(string.Empty);

    private readonly Random random = new(11);
    private int nextGroup;

    public int Total => rows.Value.Count;

    partial void OnInit() => rows.Value = Contacts(5000);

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

    private void Add(bool atStart)
    {
        var n = Demo.Fit(rows.Value.Count, Math.Max(1, Demo.Number(batch.Value, 20)));
        if (n > 0)
        {
            var copy = new List<ContactRow>(rows.Value);
            copy.InsertRange(atStart ? 0 : copy.Count, Group("New " + (++nextGroup), n));
            rows.Value = copy;
        }

        status.Value = Demo.Added(n, atStart ? "the top" : "the end");
    }

    private void GoToLetter(string letter) =>
        status.Value = list.ScrollToKey("h:" + letter) ? $"jumped to {letter}" : $"no {letter}";

    private string Hud()
    {
        var w = range.Value;
        return $"{Demo.Count(rows.Value.Count)} rows · rendering {Demo.Count(w.First)}–{Demo.Count(w.Last)} ({Demo.Count(w.Count)}){Demo.Also(status.Value)}";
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
                all.Add(new ContactRow($"c:{letter}{j}", $"{Surname(letter)} {First[random.Next(First.Length)]}", false));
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

    // Letters that take turns after the group's own, so that a name can be read out.
    private string Surname(string first)
    {
        const string vowels = "aeiou", others = "lnrstmkdv";
        var name = new System.Text.StringBuilder(first);
        var vowel = !"AEIOU".Contains(first);
        for (var left = random.Next(3, 8); left > 0; left--, vowel = !vowel)
        {
            name.Append(vowel ? vowels[random.Next(vowels.Length)] : others[random.Next(others.Length)]);
        }

        return name.ToString();
    }
}
