using HouseChat.Domain;

namespace HouseChat.Data;

/// <summary>
/// Who may see which places. A published place is visible to everyone; an unpublished one (a claimed home page that
/// is still private, section 3.4) only to its claimants. Every read that lists or looks up places goes through
/// <see cref="VisibleTo"/>, so this is the single place that decides.
/// </summary>
public static class PlaceVisibility
{
    /// <summary>
    /// The places <paramref name="viewerId"/> may see (null = signed out or not a claimant of anything). Published
    /// places, plus unpublished ones whose unit the viewer has an accepted claim on (a pending or declined claim sees nothing).
    /// </summary>
    public static IQueryable<Place> VisibleTo(this IQueryable<Place> places, HouseChatDb db, long? viewerId)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(db);
        return places.Where(p => p.IsPublished
            || (viewerId != null && db.ProjectUnits.Any(u => u.HomePlaceId == p.Id
                && db.UnitClaims.Any(c => c.UnitId == u.Id && c.UserId == viewerId && c.Status == ClaimStatus.Accepted))));
    }
}
