using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

public sealed class ProfileService(HouseChatDb db, ICurrentUser me) : IProfileService
{
    public const int MaxNameLength = 40;

    public async Task<ProfileView?> GetAsync(CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return null;
        return await db.Users.AsNoTracking().Where(u => u.Id == uid)
            .Select(u => new ProfileView(u.DisplayName, u.Handle, u.IsModerator)).SingleOrDefaultAsync(ct);
    }

    public async Task<WriteResult> SetDisplayNameAsync(string name, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        var clean = (name ?? "").Trim();
        if (clean.Length is 0 or > MaxNameLength) return new(WriteStatus.Invalid, $"Use 1 to {MaxNameLength} characters for your name.");
        if (clean.Any(char.IsControl)) return new(WriteStatus.Invalid, "That name has characters we can't show.");
        var changed = await db.Users.Where(u => u.Id == uid).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, clean), ct);
        return changed == 0 ? Gate.SignIn : WriteResults.Ok;
    }

    public async Task<IReadOnlyList<MyPage>> GetMyPagesAsync(CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return [];

        var roles = await db.Memberships.AsNoTracking().Where(m => m.UserId == uid).ToDictionaryAsync(m => m.PlaceId, m => m.Role, ct);
        // Only accepted claims make a home page yours; a pending or declined one sees nothing of it.
        var claimedHomes = await db.UnitClaims.AsNoTracking().Where(c => c.UserId == uid && c.Status == ClaimStatus.Accepted)
            .Join(db.ProjectUnits, c => c.UnitId, u => u.Id, (c, u) => u.HomePlaceId)
            .Where(h => h != null).Select(h => h!.Value).Distinct().ToListAsync(ct);
        var claimedProjects = await db.UnitClaims.AsNoTracking().Where(c => c.UserId == uid && c.Status != ClaimStatus.Declined)
            .Join(db.ProjectUnits, c => c.UnitId, u => u.Id, (c, u) => u.ProjectId).Distinct().ToListAsync(ct);

        var ids = roles.Keys.Concat(claimedHomes).Distinct().ToList();
        var places = await db.Places.VisibleTo(db, uid).AsNoTracking().Include(p => p.Parent)
            .Where(p => ids.Contains(p.Id) && p.MergedIntoId == null).ToListAsync(ct);
        var projectsWithUnits = await db.ProjectUnits.Where(u => places.Select(p => p.Id).Contains(u.ProjectId))
            .Select(u => u.ProjectId).Distinct().ToListAsync(ct);

        return places
            .OrderBy(p => p.Kind).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p =>
            {
                var home = p.Kind == PlaceKind.Property && claimedHomes.Contains(p.Id);
                var role = roles.TryGetValue(p.Id, out var r) ? r : (MembershipRole?)null;
                return new MyPage(p.Id, p.PublicSlug, p.DisplayName, p.Kind, p.Parent?.Name, role, home,
                    home ? p.IsPublished : null,
                    CanAddUnit: p.Kind == PlaceKind.Project && role == MembershipRole.Buyer
                                && projectsWithUnits.Contains(p.Id) && !claimedProjects.Contains(p.Id));
            })
            .ToList();
    }

    public async Task<IReadOnlyList<MyPendingClaim>> GetMyPendingClaimsAsync(CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return [];
        var rows = await db.UnitClaims.AsNoTracking().Where(c => c.UserId == uid && c.Status == ClaimStatus.Pending)
            .Join(db.ProjectUnits, c => c.UnitId, u => u.Id, (c, u) => new { c.UnitId, c.CreatedAt, u.ProjectId, u.Tower, u.Floor, u.Config })
            .Join(db.Places, x => x.ProjectId, p => p.Id, (x, p) => new { x.UnitId, x.CreatedAt, x.ProjectId, x.Tower, x.Floor, x.Config, p.PublicSlug, p.Name })
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);
        return rows.Select(r => new MyPendingClaim(r.UnitId, r.ProjectId, r.PublicSlug, r.Name, Place.UnitLabel(r.Tower, r.Floor, r.Config), r.CreatedAt)).ToList();
    }
}
