using System;
using System.Collections.Generic;
using NetWasm.UI;
using NetWasm.UI.Dom;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib;

/// <summary>
/// The keys of the feed pattern (WAI-ARIA APG), shared by the list, the grid and the masonry: Page Down and Page Up move
/// focus from the article that has it, or holds it, to the next and previous one, and Ctrl+Home and Ctrl+End to the
/// elements the app names before and after the feed. Each owner says which article has focus and how to focus another,
/// since a list's articles are its rows, a grid's its cells and a masonry's its tiles.
/// </summary>
internal sealed class FeedKeys
{
    // The rendered articles, by row key (a list's or masonry's) or by index (a grid's cells): only those on the page,
    // since each leaves with its row.
    private readonly Dictionary<object, Element> articles = new();

    /// <summary>Notes a rendered article, until the row it was rendered in goes.</summary>
    public void Rendered(object key, Element article)
    {
        articles[key] = article;
        OnCleanup(() =>
        {
            // A row rendered again under the same key may have replaced it already.
            if (articles.TryGetValue(key, out var current) && ReferenceEquals(current, article))
            {
                articles.Remove(key);
            }
        });
    }

    /// <summary>
    /// The keydown listener on the feed. Ctrl+Home and Ctrl+End are taken from the page only when the app named where
    /// they go when the feed was built; otherwise they keep scrolling the page as they always do.
    /// </summary>
    public Listener Listener(Func<int> focused, Func<int> count, Func<int, object> keyAt, Action<int> reveal, Action keepScroll, Element? before, Element? after)
    {
        var keys = "PageDown PageUp" + (before is null ? string.Empty : " Ctrl+Home") + (after is null ? string.Empty : " Ctrl+End");
        return On("keydown", e =>
        {
            // As the key list matches them: Page Up and Down without Ctrl, Alt or Meta; Home and End with Ctrl alone.
            var plain = !e.Ctrl && !e.Alt && !e.Meta;
            var ctrl = e.Ctrl && !e.Alt && !e.Meta;
            switch (e.Key)
            {
                case "PageDown" or "PageUp" when plain:
                    var at = focused();
                    var next = at + (e.Key == "PageDown" ? 1 : -1);
                    if (at >= 0 && next >= 0 && next < count())
                    {
                        reveal(next);
                        Focus(keyAt(next), keepScroll);
                    }

                    break;
                case "Home" when ctrl:
                    before?.FocusFirst();
                    break;
                case "End" when ctrl:
                    after?.FocusFirst();
                    break;
            }
        }, ListenerFlags.PreventDefaultKeys, keys);
    }

    // The browser scrolls to what it focuses, by where that is before rows just added are measured. The list has put the
    // article in view itself, and keeps it there as they are, so that is undone.
    private void Focus(object key, Action keepScroll)
    {
        if (articles.TryGetValue(key, out var article))
        {
            article.Focus();
            keepScroll();
            return;
        }

        // Not rendered yet: once the update that renders it has reached the page.
        Scheduler.AfterFlush(() =>
        {
            if (articles.TryGetValue(key, out var shown))
            {
                shown.Focus();
                keepScroll();
            }
        });
    }
}
