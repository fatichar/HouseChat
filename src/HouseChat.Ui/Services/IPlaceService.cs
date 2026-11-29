using HouseChat.Domain;

namespace HouseChat.Ui.Services;

/// <summary>
/// UI components depend only on interfaces like these. The web host implements them
/// against the database; the MAUI app (later) implements them over the HTTP API.
/// </summary>
public interface IFeedService
{
    Task<FeedPage> GetFeedAsync(FeedQuery query, CancellationToken ct = default);
}

public interface IPlaceService
{
    Task<PlaceLookup> FindAsync(string slug, CancellationToken ct = default);

    /// <summary>Top-level posts, newest first, each with its replies (one level). Null thread = all threads.</summary>
    Task<IReadOnlyList<PostView>> GetPostsAsync(long placeId, string? threadKey = null, PostKind? kind = null, CancellationToken ct = default);

    /// <summary>The latest messages of one thread in time order (oldest first), replies included with a quote.</summary>
    Task<IReadOnlyList<ChatMessage>> GetChatAsync(long placeId, string threadKey, CancellationToken ct = default);

    Task<IReadOnlyList<UnitSummary>> GetUnitsAsync(long projectId, CancellationToken ct = default);

    Task<PeopleSummary> GetPeopleAsync(long placeId, CancellationToken ct = default);
}
