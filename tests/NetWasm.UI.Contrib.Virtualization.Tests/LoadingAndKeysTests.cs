using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>What a list says while it loads, and what it does with keys it doesn't know.</summary>
public class LoadingAndKeysTests
{
    private sealed record Item(int Id);

    [Fact]
    public void Paged_items_without_a_key_are_found_by_their_index_only()
    {
        var list = new VirtualList<Item>
        {
            ItemsProvider = (start, count, _) =>
                Task.FromResult(new ItemsPage<Item>(Enumerable.Range(start, count).Select(i => new Item(i)).ToList(), 200)),
            Row = new Slot<Item>(i => Text("item " + i.Id)),
        };
        using var r = TestRenderer.Render(list);

        Assert.True(list.ScrollToKey(150));
        Assert.False(list.ScrollToKey(200));
        Assert.False(list.ScrollToKey("150"));
    }

    [Fact]
    public async Task A_masonry_is_busy_while_it_loads_more_and_loads_again_after_it_grew()
    {
        var items = new Signal<IReadOnlyList<Item>>([new Item(0), new Item(1)]);
        var loads = new List<TaskCompletionSource>();
        var masonry = new VirtualMasonry<Item>
        {
            Items = () => items.Value,
            Key = i => i.Id,
            Lanes = 2,
            InitialWidth = 400,
            InitialViewport = 500,
            DefaultSize = 100,
            OnNearEnd = _ =>
            {
                loads.Add(new TaskCompletionSource());
                return loads[^1].Task;
            },
            Item = new Slot<Item>(i => Text("item " + i.Id)),
        };
        using var r = TestRenderer.Render(masonry);

        Assert.Single(loads);
        Assert.NotEmpty(r.FindAll("[aria-busy=true]"));

        items.Value = [.. items.Value, new Item(2)];
        loads[0].SetResult();
        await Task.Yield();
        Assert.Equal(2, loads.Count);

        // This one brings nothing: it isn't asked for again.
        loads[1].SetResult();
        await Task.Yield();
        Assert.Equal(2, loads.Count);
        Assert.Empty(r.FindAll("[aria-busy=true]"));
    }
}
