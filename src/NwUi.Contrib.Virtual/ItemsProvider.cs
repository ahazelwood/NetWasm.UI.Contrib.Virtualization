using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NwUi.Contrib.Virtual;

/// <summary>
/// Loads <paramref name="count"/> items from <paramref name="start"/>, for a list whose items come in pages (a server
/// API, a database). The result says how many items the whole list has.
/// </summary>
public delegate Task<ItemsPage<T>> ItemsProvider<T>(int start, int count, CancellationToken cancellationToken);

/// <summary>One page from an <see cref="ItemsProvider{T}"/>.</summary>
public sealed class ItemsPage<T>
{
    public ItemsPage(IReadOnlyList<T> items, int totalCount)
    {
        Items = items ?? throw new ArgumentNullException(nameof(items));
        TotalCount = totalCount;
    }

    /// <summary>The items of the page, from its start; fewer than asked for at the end of the list.</summary>
    public IReadOnlyList<T> Items { get; }

    /// <summary>How many items the whole list has.</summary>
    public int TotalCount { get; }
}
