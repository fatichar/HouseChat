using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

/// <summary>Joining pages, changing role, leaving, and claiming a flat (which creates its private home page).</summary>
public sealed class MembershipService(HouseChatDb db, ICurrentUser me, IPostingPolicy policy) : IMembershipService
{
    public async Task<PlaceAccess> GetAccessAsync(long placeId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return PlaceAccess.None;
        var place = await db.Places.VisibleTo(db, uid).AsNoTracking().SingleOrDefaultAsync(p => p.Id == placeId, ct);
        if (place is null) return PlaceAccess.None with { SignedIn = true };
        var role = await db.Memberships.Where(m => m.UserId == uid && m.PlaceId == placeId).Select(m => (MembershipRole?)m.Role).SingleOrDefaultAsync(ct);
        var claimant = await Gate.IsClaimantAsync(db, uid, placeId, ct); // accepted claims only

        // Projects: what this role may do in each topic the member can see (Residents only once it is open), and whether they may start a petition.
        IReadOnlyDictionary<string, TopicAccess>? topics = null;
        var canStart = false;
        if (role is { } r && place.Kind == PlaceKind.Project)
        {
            topics = (await policy.TopicsForAsync(placeId, r, ct)).Where(t => t.Key != TopicKeys.Residents || place.ResidentsOpen).ToDictionary(t => t.Key, t => t.Value);
            canStart = place.IsPublished && (await policy.PetitionStartersAsync(placeId, ct)).Contains(r);
        }
        return new PlaceAccess(true, role, claimant, place.IsPublished, role is not null && place.IsPublished, topics, canStart);
    }

    public async Task<IReadOnlyList<UnitChoice>> GetUnitChoicesAsync(long projectId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return [];
        if (!await db.Places.VisibleTo(db, uid).AnyAsync(p => p.Id == projectId && p.Kind == PlaceKind.Project && p.MergedIntoId == null, ct)) return [];
        var rows = await db.ProjectUnits.AsNoTracking().Where(u => u.ProjectId == projectId)
            .Select(u => new
            {
                u.Id, u.Tower, u.UnitNoPrivate, u.Floor, u.Config,
                // Your own claim, or the flat you gave as a tenant: both preselect in the picker.
                Mine = db.UnitClaims.Any(c => c.UnitId == u.Id && c.UserId == uid && c.Status != ClaimStatus.Declined)
                       || db.Memberships.Any(m => m.UserId == uid && m.UnitId == u.Id),
            })
            .ToListAsync(ct);
        return rows
            .OrderBy(r => r.Tower ?? "", StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Floor ?? int.MaxValue).ThenBy(r => r.UnitNoPrivate, StringComparer.OrdinalIgnoreCase)
            .Select(r => new UnitChoice(r.Id, r.Tower, r.UnitNoPrivate, r.Floor, r.Config, r.Mine))
            .ToList();
    }

    public async Task<WriteResult<JoinResult>> JoinAsync(long placeId, MembershipRole role, long? unitId = null, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<JoinResult>(Gate.SignIn);
        if (!Enum.IsDefined(role)) return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "Pick how you are connected.");
        if (unitId is not null && !GivesFlat(role))
            return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "Only existing buyers and tenants give their flat.");

        return await WithRetryAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var place = await Gate.PlaceAsync(db, uid, placeId, ct);
            if (place is null) return WriteResults.Fail<JoinResult>(Gate.Missing);
            if (unitId is not null && place.Kind != PlaceKind.Project)
                return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "A flat is given on the project page.");
            if (await db.Memberships.AnyAsync(m => m.UserId == uid && m.PlaceId == placeId, ct))
                return WriteResults.Fail<JoinResult>(WriteStatus.Conflict, "You've already joined this page. Change your role instead.");

            ProjectUnit? unit = null;
            if (unitId is { } wanted)
            {
                unit = await db.ProjectUnits.FirstOrDefaultAsync(u => u.Id == wanted && u.ProjectId == placeId, ct);
                if (unit is null) return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "That flat isn't on this project's list.");
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // A tenant's flat is kept on the membership; only an existing buyer's makes a claim.
            db.Memberships.Add(new Membership { UserId = uid, PlaceId = placeId, Role = role, UnitId = role == MembershipRole.Tenant ? unit?.Id : null });
            var result = unit is null || role != MembershipRole.Buyer ? new JoinResult(role, false, false, null, false) : await ClaimAsync(uid, place, unit, role, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return WriteResults.Success(result);
        });
    }

    public async Task<WriteResult<JoinResult>> AddUnitAsync(long projectId, long unitId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<JoinResult>(Gate.SignIn);
        return await WithRetryAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var project = await Gate.PlaceAsync(db, uid, projectId, ct);
            if (project is null || project.Kind != PlaceKind.Project) return WriteResults.Fail<JoinResult>(Gate.Missing);
            var membership = await Gate.MembershipAsync(db, uid, projectId, ct);
            if (membership is null) return WriteResults.Fail<JoinResult>(Gate.NeedMembership);
            if (membership.Role != MembershipRole.Buyer)
                return WriteResults.Fail<JoinResult>(WriteStatus.Forbidden, "Only existing buyers give their flat.");
            var unit = await db.ProjectUnits.FirstOrDefaultAsync(u => u.Id == unitId && u.ProjectId == projectId, ct);
            if (unit is null) return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "That flat isn't on this project's list.");
            var existing = await db.UnitClaims.Where(c => c.UnitId == unitId && c.UserId == uid).Select(c => (ClaimStatus?)c.Status).SingleOrDefaultAsync(ct);
            if (existing == ClaimStatus.Accepted) return WriteResults.Fail<JoinResult>(WriteStatus.Conflict, "That flat is already on your profile.");
            if (existing == ClaimStatus.Pending) return WriteResults.Fail<JoinResult>(WriteStatus.Conflict, "Your claim on that flat is waiting for an owner to accept it.");

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await ClaimAsync(uid, project, unit, membership.Role, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return WriteResults.Success(result);
        });
    }

    public async Task<WriteResult<JoinResult>> ChangeRoleAsync(long placeId, MembershipRole role, long? unitId = null, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<JoinResult>(Gate.SignIn);
        if (!Enum.IsDefined(role)) return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "Pick how you are connected.");
        if (unitId is not null && !GivesFlat(role))
            return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "Only existing buyers and tenants give their flat.");

        return await WithRetryAsync(async () =>
        {
            Gate.Fresh(db);
            var membership = await Gate.MembershipAsync(db, uid, placeId, ct);
            if (membership is null) return WriteResults.Fail<JoinResult>(Gate.NeedMembership);

            ProjectUnit? unit = null;
            if (unitId is { } wanted)
            {
                var place = await Gate.PlaceAsync(db, uid, placeId, ct);
                if (place is null) return WriteResults.Fail<JoinResult>(Gate.Missing);
                if (place.Kind != PlaceKind.Project) return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "A flat is given on the project page.");
                unit = await db.ProjectUnits.FirstOrDefaultAsync(u => u.Id == wanted && u.ProjectId == placeId, ct);
                if (unit is null) return WriteResults.Fail<JoinResult>(WriteStatus.Invalid, "That flat isn't on this project's list.");
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            membership.Role = role;
            // Leaving the tenant role clears the tenant's flat. Leaving the existing-buyer role does not touch claims: the flat
            // is still theirs (as with leaving a project), so its home page and their access to it stay.
            if (role != MembershipRole.Tenant) membership.UnitId = null;
            else if (unit is not null) membership.UnitId = unit.Id;

            var result = new JoinResult(role, false, false, null, false);
            if (unit is not null && role == MembershipRole.Buyer)
            {
                var project = await Gate.PlaceAsync(db, uid, placeId, ct);
                result = await ClaimAsync(uid, project!, unit, role, ct);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return WriteResults.Success(result);
        });
    }

    /// <summary>Existing buyers (a claim) and tenants / residents (a private note on their membership) give the flat they live in.</summary>
    private static bool GivesFlat(MembershipRole role) => role is MembershipRole.Buyer or MembershipRole.Tenant;

    public async Task<WriteResult> LeaveAsync(long placeId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        var removed = await db.Memberships.Where(m => m.UserId == uid && m.PlaceId == placeId).ExecuteDeleteAsync(ct);
        return removed == 0 ? Gate.NeedMembership : WriteResults.Ok;
    }

    /// <summary>
    /// Records the claim. The first claim of a flat (nobody holds an accepted claim) is accepted at once: it creates the private
    /// home page and the claimant belongs to it. A claim on a flat that already has an accepted claimant is Pending: no
    /// membership of the home page and no access until a current claimant (or a moderator) accepts it. A page that already
    /// exists for the flat (added by hand before) is linked as it is. A declined person may claim again, which makes it pending
    /// again. The caller commits the surrounding transaction.
    /// </summary>
    private async Task<JoinResult> ClaimAsync(long uid, Place project, ProjectUnit unit, MembershipRole role, CancellationToken ct)
    {
        // Two first claims at once must not both be accepted: queue them on the flat's row for the rest of the transaction.
        await db.Database.ExecuteSqlAsync($"SELECT id FROM project_units WHERE id = {unit.Id} FOR UPDATE", ct);
        var claim = await db.UnitClaims.FirstOrDefaultAsync(c => c.UnitId == unit.Id && c.UserId == uid, ct);
        if (claim is null || claim.Status == ClaimStatus.Declined)
        {
            var anyAccepted = await db.UnitClaims.AnyAsync(c => c.UnitId == unit.Id && c.UserId != uid && c.Status == ClaimStatus.Accepted, ct);
            var status = anyAccepted ? ClaimStatus.Pending : ClaimStatus.Accepted;
            if (claim is null) db.UnitClaims.Add(claim = new UnitClaim { UnitId = unit.Id, UserId = uid, Status = status });
            else
            {
                claim.Status = status;
                claim.CreatedAt = DateTimeOffset.UtcNow;
                claim.DecidedById = null;
                claim.DecidedAt = null;
            }
        }
        if (claim.Status == ClaimStatus.Pending) return new JoinResult(role, true, false, null, false, ClaimPending: true);

        Place? home = null;
        var created = false;
        if (unit.HomePlaceId is { } existingId)
            home = await db.Places.FirstOrDefaultAsync(p => p.Id == existingId, ct);
        home ??= await db.Places.FirstOrDefaultAsync(p => p.CanonicalKey == unit.CanonicalKey && p.MergedIntoId == null, ct);
        if (home is null)
        {
            home = Place.NewUnit(project, unit.Tower, unit.UnitNoPrivate, unit.Floor, unit.Config, uid);
            home.IsPublished = false;
            db.Places.Add(home);
            created = true;
        }
        await db.SaveChangesAsync(ct); // gives a new page its id
        unit.HomePlaceId = home.Id;
        if (!await db.Memberships.AnyAsync(m => m.UserId == uid && m.PlaceId == home.Id, ct))
            db.Memberships.Add(new Membership { UserId = uid, PlaceId = home.Id, Role = role });
        return new JoinResult(role, true, created, home.PublicSlug, home.IsPublished);
    }

    public async Task<WriteResult> WithdrawClaimAsync(long unitId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        Gate.Fresh(db);
        var removed = await db.UnitClaims.Where(c => c.UnitId == unitId && c.UserId == uid && c.Status == ClaimStatus.Pending).ExecuteDeleteAsync(ct);
        return removed == 0 ? Gate.Missing : WriteResults.Ok;
    }

    /// <summary>Two people claiming the same first flat at once can collide on the page's unique key; the loser retries and finds it.</summary>
    private static async Task<WriteResult<T>> WithRetryAsync<T>(Func<Task<WriteResult<T>>> attempt)
    {
        try
        {
            return await attempt();
        }
        catch (DbUpdateException)
        {
            try
            {
                return await attempt();
            }
            catch (DbUpdateException)
            {
                return WriteResults.Fail<T>(WriteStatus.Conflict, "Someone else changed this at the same time. Try again.");
            }
        }
    }
}
