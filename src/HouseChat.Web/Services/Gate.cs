using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

/// <summary>The checks every write shares: who is asking, which page they may see, whether they belong to it.</summary>
internal static class Gate
{
    public static readonly WriteResult SignIn = new(WriteStatus.NotSignedIn, "Sign in first.");
    public static readonly WriteResult Missing = new(WriteStatus.NotFound, "That page or message doesn't exist.");
    public static readonly WriteResult NeedMembership = new(WriteStatus.NotMember, "Join this page to take part.");
    public static readonly WriteResult Closed = new(WriteStatus.Forbidden, "This page is private for now, so its discussion is closed.");

    /// <summary>
    /// Starts a write from what the database says now. In an interactive session one context serves every call for as long
    /// as the circuit lives, and EF Core never refreshes an entity it already tracks: without this a co-owner's publish or
    /// unpublish, or a role changed in another tab, would be invisible here (a private page would still look published,
    /// and setting a value the stale copy already holds would save nothing). Calls are serialised by ServiceGate.
    /// </summary>
    public static void Fresh(HouseChatDb db) => db.ChangeTracker.Clear();

    /// <summary>A live (not merged away) page the member may see, tracked. Null = "not found", including private pages of others.</summary>
    public static Task<Place?> PlaceAsync(HouseChatDb db, long? viewer, long placeId, CancellationToken ct) =>
        db.Places.VisibleTo(db, viewer).FirstOrDefaultAsync(p => p.Id == placeId && p.MergedIntoId == null, ct);

    public static Task<bool> IsClaimantAsync(HouseChatDb db, long userId, long placeId, CancellationToken ct) =>
        db.UnitClaims.AnyAsync(c => c.UserId == userId && c.Status == ClaimStatus.Accepted && db.ProjectUnits.Any(u => u.Id == c.UnitId && u.HomePlaceId == placeId), ct);

    public static Task<Membership?> MembershipAsync(HouseChatDb db, long userId, long placeId, CancellationToken ct) =>
        db.Memberships.FirstOrDefaultAsync(m => m.UserId == userId && m.PlaceId == placeId, ct);

    /// <summary>Null when the member may take part: the page is published and they belong to it.</summary>
    public static async Task<WriteResult?> TakePartAsync(HouseChatDb db, long userId, Place place, CancellationToken ct)
    {
        if (!place.IsPublished) return Closed;
        return await db.Memberships.AnyAsync(m => m.UserId == userId && m.PlaceId == place.Id, ct) ? null : NeedMembership;
    }
}
