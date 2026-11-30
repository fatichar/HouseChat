namespace HouseChat.Ui.Services;

public enum PlaceEventKind { PostAdded, PostEdited, PostDeleted, ReactionChanged, PollVoted, PetitionCreated, PetitionSigned, PetitionUpdated, PetitionClosed }

/// <summary>What happened to which message on which page. Handlers refetch what they show (see <see cref="IPlaceService.GetMessageAsync"/>).</summary>
public sealed record PlaceEvent(PlaceEventKind Kind, long PlaceId, long PostId);

// Petition events (PetitionCreated, PetitionSigned, PetitionUpdated, PetitionClosed) carry the petition's card message as PostId:
// a chat refetches that message to refresh the card, and the Board refetches its list. PetitionCreated is followed by PostAdded for the card.

/// <summary>
/// The live-update bus: one subscription list per page. Writes publish after their transaction commits.
/// In the web host this is an in-process singleton (the SignalR hub for MAUI comes later). Handlers run on the
/// publisher's thread: they must be quick and must not throw; a Blazor component should dispose its subscription
/// and use <c>InvokeAsync(StateHasChanged)</c> inside the handler.
/// </summary>
public interface IPlaceEvents
{
    /// <summary>Calls <paramref name="handler"/> for every event on that page until the returned subscription is disposed.</summary>
    IDisposable Subscribe(long placeId, Action<PlaceEvent> handler);

    /// <summary>Delivers an event to the current subscribers of its page. A failing handler never affects the others or the caller.</summary>
    void Publish(PlaceEvent e);
}
