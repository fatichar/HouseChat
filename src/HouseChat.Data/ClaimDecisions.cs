using HouseChat.Domain;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data;

/// <summary>
/// Accepting or declining a pending flat claim (section 3.4), shared by the claimants' own screens and the moderator console
/// so both apply the same rules. The caller has already checked who is allowed to decide.
/// </summary>
public static class ClaimDecisions
{
    /// <summary>Accepts a pending claim and makes the claimant a member of the home page. False when there is no such pending claim.</summary>
    public static async Task<bool> AcceptAsync(HouseChatDb db, long unitId, long userId, long? decidedById, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var claim = await db.UnitClaims.FirstOrDefaultAsync(c => c.UnitId == unitId && c.UserId == userId && c.Status == ClaimStatus.Pending, ct);
        if (claim is null) return false;
        var unit = await db.ProjectUnits.AsNoTracking().FirstAsync(u => u.Id == unitId, ct);
        claim.Status = ClaimStatus.Accepted;
        claim.DecidedById = decidedById;
        claim.DecidedAt = DateTimeOffset.UtcNow;
        if (unit.HomePlaceId is { } homeId && !await db.Memberships.AnyAsync(m => m.UserId == userId && m.PlaceId == homeId, ct))
        {
            // Claims are only ever made as a buyer; keep whatever they have changed it to on the project since.
            var role = await db.Memberships.Where(m => m.UserId == userId && m.PlaceId == unit.ProjectId)
                .Select(m => (MembershipRole?)m.Role).SingleOrDefaultAsync(ct) ?? MembershipRole.Buyer;
            db.Memberships.Add(new Membership { UserId = userId, PlaceId = homeId, Role = role });
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Declines a pending claim. The person may claim the flat again later. False when there is no such pending claim.</summary>
    public static async Task<bool> DeclineAsync(HouseChatDb db, long unitId, long userId, long? decidedById, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var claim = await db.UnitClaims.FirstOrDefaultAsync(c => c.UnitId == unitId && c.UserId == userId && c.Status == ClaimStatus.Pending, ct);
        if (claim is null) return false;
        claim.Status = ClaimStatus.Declined;
        claim.DecidedById = decidedById;
        claim.DecidedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }
}
