using HouseChat.Ui.Services;

namespace HouseChat.Web.Services;

/// <summary>
/// The in-process live-update bus (singleton). Subscriptions are kept per page; publishing copies the page's list under a
/// lock and calls the handlers outside it, so handlers may subscribe or unsubscribe freely and one failing handler never
/// stops the rest.
/// </summary>
public sealed class PlaceEventBus : IPlaceEvents
{
    private readonly Lock _gate = new();
    private readonly Dictionary<long, List<Subscription>> _byPlace = [];

    public IDisposable Subscribe(long placeId, Action<PlaceEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var sub = new Subscription(this, placeId, handler);
        lock (_gate)
        {
            if (!_byPlace.TryGetValue(placeId, out var list)) _byPlace[placeId] = list = [];
            list.Add(sub);
        }
        return sub;
    }

    public void Publish(PlaceEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Subscription[] targets;
        lock (_gate)
            targets = _byPlace.TryGetValue(e.PlaceId, out var list) ? [.. list] : [];
        foreach (var t in targets)
        {
            try
            {
                t.Handler(e);
            }
#pragma warning disable CA1031 // a subscriber (a closed circuit, say) must never break the writer or other subscribers
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }
    }

    private void Remove(Subscription sub)
    {
        lock (_gate)
        {
            if (!_byPlace.TryGetValue(sub.PlaceId, out var list)) return;
            list.Remove(sub);
            if (list.Count == 0) _byPlace.Remove(sub.PlaceId);
        }
    }

    private sealed class Subscription(PlaceEventBus bus, long placeId, Action<PlaceEvent> handler) : IDisposable
    {
        public long PlaceId { get; } = placeId;
        public Action<PlaceEvent> Handler { get; } = handler;
        public void Dispose() => bus.Remove(this);
    }
}
