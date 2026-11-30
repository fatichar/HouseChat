using HouseChat.Domain;

namespace HouseChat.Ui.Services;

/// <summary>
/// UI components depend only on interfaces like these. The web host implements them
/// against the database; the MAUI app (later) implements them over the HTTP API.
/// </summary>
public interface IFeedService
{
    Task<FeedPage> GetFeedAsync(FeedQuery query, CancellationToken ct = default);

    /// <summary>Places a moderator has featured, in carousel order; projects and homes together.</summary>
    Task<IReadOnlyList<FeaturedItem>> GetFeaturedAsync(string? city = null, CancellationToken ct = default);

    /// <summary>Cities that have at least one place, for the city picker.</summary>
    Task<IReadOnlyList<string>> GetCitiesAsync(CancellationToken ct = default);
}

public interface IBuilderService
{
    Task<BuilderLookup> FindAsync(string slug, CancellationToken ct = default);
}

public interface IPlaceService
{
    Task<PlaceLookup> FindAsync(string slug, CancellationToken ct = default);

    /// <summary>Top-level posts, newest first, each with its replies (one level). Null thread = all threads.</summary>
    Task<IReadOnlyList<PostView>> GetPostsAsync(long placeId, string? threadKey = null, PostKind? kind = null, CancellationToken ct = default);

    /// <summary>The latest messages of one thread in time order (oldest first), replies included with a quote.</summary>
    Task<IReadOnlyList<ChatMessage>> GetChatAsync(long placeId, string threadKey, CancellationToken ct = default);

    /// <summary>One message as the chat shows it (null if it is deleted, not on that page, or the page isn't visible to the viewer). Used to render live updates.</summary>
    Task<ChatMessage?> GetMessageAsync(long placeId, long postId, CancellationToken ct = default);

    Task<IReadOnlyList<UnitSummary>> GetUnitsAsync(long projectId, CancellationToken ct = default);

    Task<PeopleSummary> GetPeopleAsync(long placeId, CancellationToken ct = default);
}
