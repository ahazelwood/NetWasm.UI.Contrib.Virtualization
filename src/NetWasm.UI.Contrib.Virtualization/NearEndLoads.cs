using System;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace NetWasm.UI.Contrib;

/// <summary>What <see cref="NearEndLoads"/> asks of the list or masonry it loads more for.</summary>
internal interface INearEndOwner
{
    Func<CancellationToken, Task>? OnNearEnd { get; }

    Func<bool>? HasMore { get; }

    Slot<BoundedLoader>? LoadError { get; }

    int MaxAttempts { get; }

    int RetryDelayMs { get; }

    double NearEndThreshold { get; }

    int Count { get; }

    // How far, in pixels, the content goes on below the view.
    double RemainingBelow { get; }

    // Works out the view again after a load, which may ask for the next one.
    void AfterLoad();
}

/// <summary>
/// Loading more near the end (OnNearEnd), an optional part of a list or masonry (see <see cref="GroupFeature"/>). The
/// component holds one only when the app set OnNearEnd, and an override of a type never made isn't compiled into the app.
/// </summary>
internal abstract class NearEndFeature
{
    public abstract BoundedLoader? Loader { get; }

    public abstract bool Busy { get; }

    public abstract bool Failed { get; }

    public abstract void Prepare();

    public abstract void Check();

    public abstract Node ErrorRow();

    public abstract void Dispose();
}

/// <summary>
/// The loader, the count a load started from, and the count at which a load brought nothing. Made only by the
/// <c>OnNearEnd</c> setters.
/// </summary>
internal sealed class NearEndLoads : NearEndFeature
{
    private readonly INearEndOwner owner;
    private BoundedLoader? loader;
    private int from = -1;
    private int exhaustedAt = -1;

    public NearEndLoads(INearEndOwner owner) => this.owner = owner;

    public override BoundedLoader? Loader => loader;

    public override bool Busy => loader?.State is LoadState.Loading or LoadState.Waiting;

    public override bool Failed => loader?.State == LoadState.Failed;

    public override void Prepare() => loader = new BoundedLoader(owner.OnNearEnd!, Loaded, owner.MaxAttempts, owner.RetryDelayMs);

    public override void Check()
    {
        if (loader is null || HydrationData.IsServerRendering || loader.State != LoadState.Idle)
        {
            return;
        }

        // A load that brought nothing isn't repeated until the list changes, so a feed at its end doesn't ask forever.
        if (exhaustedAt == owner.Count || (owner.HasMore is { } more && !more()))
        {
            return;
        }

        if (owner.RemainingBelow > owner.NearEndThreshold)
        {
            return;
        }

        from = owner.Count;
        loader.Start();
    }

    public override Node ErrorRow()
    {
        if (owner.LoadError is { } slot)
        {
            return Div(Attr("data-load-error", string.Empty), slot.With(loader!));
        }

        return Div(
            Attr("data-load-error", string.Empty),
            Attr("role", "alert"),
            Span("Couldn't load more items. "),
            Button(Type("button"), OnClick(() => loader!.Retry()), "Retry"));
    }

    public override void Dispose() => loader?.Dispose();

    private void Loaded()
    {
        if (owner.Count == from)
        {
            exhaustedAt = owner.Count;
        }

        // The new items may still leave the end in reach: the owner's update asks again, once per load.
        owner.AfterLoad();
    }
}
