using System.Text.Json;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data.Tests;

// A tenant / resident's flat (section 3.4): recorded privately on the membership, never a claim. Role changes ask for the flat too.
public sealed partial class WriteTests
{
    private async Task<long?> TenantUnitOfAsync(User user, long projectId)
    {
        await using var db = fx.NewDb();
        return await db.Memberships.Where(m => m.UserId == user.Id && m.PlaceId == projectId).Select(m => m.UnitId).SingleAsync();
    }

    private async Task<int> ClaimCountAsync(User user)
    {
        await using var db = fx.NewDb();
        return await db.UnitClaims.CountAsync(c => c.UserId == user.Id);
    }

    [Fact]
    public async Task A_tenant_joins_with_a_flat_that_is_stored_privately_and_is_not_a_claim()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, _) = await OwnerWithPrivateHomeAsync(w, "1203");
        using var o = As(owner);
        Assert.True((await o.Home.AddNoteAsync(homeId, "SECRETNOTE-tenant-check")).Ok);
        var unitId = await UnitAsync(w.ProjectId, "1203");

        var tenant = await NewUserAsync();
        using var t = As(tenant);
        var joined = await t.Members.JoinAsync(w.ProjectId, MembershipRole.Tenant, unitId);
        Assert.True(joined.Ok, joined.Error);
        Assert.False(joined.Value!.ClaimedUnit);
        Assert.False(joined.Value.ClaimPending);
        Assert.Null(joined.Value.HomeSlug);
        Assert.Equal(unitId, await TenantUnitOfAsync(tenant, w.ProjectId));
        Assert.Equal(0, await ClaimCountAsync(tenant));

        // No access to the owners' private page, record, notes or photos, and no approval powers.
        Assert.Null(await t.Home.GetAsync(homeId));
        Assert.False((await t.Members.GetAccessAsync(homeId)).IsClaimant);
        Assert.Equal(WriteStatus.NotFound, (await t.Home.AddNoteAsync(homeId, "x")).Status);
        Assert.Equal(WriteStatus.NotFound, (await t.Home.PublishAsync(homeId)).Status);
        Assert.Equal(WriteStatus.NotFound, (await t.Members.JoinAsync(homeId, MembershipRole.Tenant)).Status);
        Assert.DoesNotContain(await t.Profile.GetMyPagesAsync(), p => p.IsHome);
        Assert.Empty(await t.Profile.GetMyPendingClaimsAsync());
        Assert.Empty(await t.Home.GetClaimRequestsAsync());
        Assert.DoesNotContain("SECRETNOTE", JsonSerializer.Serialize(await t.Profile.GetMyPagesAsync()), StringComparison.Ordinal);

        // The picker preselects it for them, and for nobody else.
        Assert.Contains(await t.Members.GetUnitChoicesAsync(w.ProjectId), c => c.UnitId == unitId && c.Mine);
        using var other = As(await NewUserAsync());
        Assert.DoesNotContain(await other.Members.GetUnitChoicesAsync(w.ProjectId), c => c.UnitId == unitId && c.Mine);

        // A tenant's flat that nobody owns creates no home page either.
        var second = await NewUserAsync();
        using var s = As(second);
        var free = await UnitAsync(w.ProjectId, "1301");
        Assert.True((await s.Members.JoinAsync(w.ProjectId, MembershipRole.Tenant, free)).Ok);
        await using var db = fx.NewDb();
        Assert.Null((await db.ProjectUnits.SingleAsync(u => u.Id == free)).HomePlaceId);
    }

    [Fact]
    public async Task A_flat_from_another_project_or_for_another_role_is_refused()
    {
        var w = await NewWorldAsync();
        await using var db = fx.NewDb();
        var foreign = await db.ProjectUnits.Where(u => u.ProjectId == w.OtherProjectId).Select(u => u.Id).FirstAsync();
        var mine = await UnitAsync(w.ProjectId, "1203");

        var user = await NewUserAsync();
        using var a = As(user);
        Assert.Equal(WriteStatus.Invalid, (await a.Members.JoinAsync(w.ProjectId, MembershipRole.Tenant, foreign)).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, foreign)).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Members.JoinAsync(w.ProjectId, MembershipRole.Prospect, mine)).Status);
        Assert.Equal(0, await db.Memberships.CountAsync(m => m.UserId == user.Id));

        var member = await MemberAsync(w.ProjectId, MembershipRole.Prospect);
        using var m = As(member);
        Assert.Equal(WriteStatus.Invalid, (await m.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant, foreign)).Status);
        Assert.Equal(WriteStatus.Invalid, (await m.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Buyer, foreign)).Status);
        Assert.Equal(WriteStatus.Invalid, (await m.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Broker, mine)).Status);
        Assert.Equal(MembershipRole.Prospect, (await m.Db.Memberships.AsNoTracking().SingleAsync(x => x.UserId == member.Id && x.PlaceId == w.ProjectId)).Role);
        Assert.Null(await TenantUnitOfAsync(member, w.ProjectId));
        Assert.Equal(0, await ClaimCountAsync(member));
    }

    [Fact]
    public async Task Changing_role_to_existing_buyer_with_a_flat_claims_it_like_joining_does()
    {
        var w = await NewWorldAsync();
        var user = await MemberAsync(w.ProjectId, MembershipRole.Prospect);
        using var a = As(user);
        var unitId = await UnitAsync(w.ProjectId, "1204");

        var changed = await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Buyer, unitId);
        Assert.True(changed.Ok, changed.Error);
        Assert.True(changed.Value!.ClaimedUnit);
        Assert.True(changed.Value.HomePageCreated);
        Assert.NotNull(changed.Value.HomeSlug);
        Assert.False(changed.Value.HomePagePublished);
        Assert.Equal(MembershipRole.Buyer, (await a.Db.Memberships.AsNoTracking().SingleAsync(m => m.UserId == user.Id && m.PlaceId == w.ProjectId)).Role);
        Assert.Null(await TenantUnitOfAsync(user, w.ProjectId)); // a buyer's flat is a claim, not the tenant field

        await using var db = fx.NewDb();
        var claim = await db.UnitClaims.SingleAsync(c => c.UserId == user.Id);
        Assert.Equal(ClaimStatus.Accepted, claim.Status);
        var home = await db.Places.SingleAsync(p => p.PublicSlug == changed.Value.HomeSlug);
        Assert.False(home.IsPublished);
        Assert.Equal((await db.ProjectUnits.SingleAsync(u => u.Id == unitId)).HomePlaceId, home.Id);
        Assert.True(await db.Memberships.AnyAsync(m => m.UserId == user.Id && m.PlaceId == home.Id && m.Role == MembershipRole.Buyer));
        Assert.NotNull(await a.Home.GetAsync(home.Id));

        // A second person changing to buyer on the same flat waits for an owner, as a join would.
        var later = await MemberAsync(w.ProjectId, MembershipRole.Tenant);
        using var b = As(later);
        var pending = await b.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Buyer, unitId);
        Assert.True(pending.Ok, pending.Error);
        Assert.True(pending.Value!.ClaimPending);
        Assert.Null(await b.Home.GetAsync(home.Id));

        // Without a flat (no unit list, or skipped) the role changes and nothing is claimed.
        var skipper = await MemberAsync(w.ProjectId, MembershipRole.Prospect);
        using var c = As(skipper);
        var bare = await c.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Buyer);
        Assert.True(bare.Ok && !bare.Value!.ClaimedUnit);
        Assert.Equal(0, await ClaimCountAsync(skipper));
    }

    [Fact]
    public async Task Changing_role_to_tenant_records_the_flat_and_leaving_tenant_clears_it()
    {
        var w = await NewWorldAsync();
        var user = await MemberAsync(w.ProjectId, MembershipRole.Prospect);
        using var a = As(user);
        var unitId = await UnitAsync(w.ProjectId, "1102");

        var changed = await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant, unitId);
        Assert.True(changed.Ok, changed.Error);
        Assert.False(changed.Value!.ClaimedUnit);
        Assert.Equal(unitId, await TenantUnitOfAsync(user, w.ProjectId));
        Assert.Equal(0, await ClaimCountAsync(user));

        // Tenant to tenant with a different flat replaces it; with none, keeps it.
        var other = await UnitAsync(w.ProjectId, "1103");
        Assert.True((await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant, other)).Ok);
        Assert.Equal(other, await TenantUnitOfAsync(user, w.ProjectId));
        Assert.True((await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant)).Ok);
        Assert.Equal(other, await TenantUnitOfAsync(user, w.ProjectId));

        Assert.True((await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Broker)).Ok);
        Assert.Null(await TenantUnitOfAsync(user, w.ProjectId));

        // Tenant to buyer: the flat becomes a claim and the tenant field is cleared.
        Assert.True((await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant, other)).Ok);
        var toBuyer = await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Buyer, other);
        Assert.True(toBuyer.Ok && toBuyer.Value!.ClaimedUnit, toBuyer.Error);
        Assert.Null(await TenantUnitOfAsync(user, w.ProjectId));

        // Leaving the project removes the tenant's flat with the membership.
        var tenant = await MemberAsync(w.ProjectId, MembershipRole.Tenant);
        using var t = As(tenant);
        Assert.True((await t.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant, unitId)).Ok);
        Assert.True((await t.Members.LeaveAsync(w.ProjectId)).Ok);
        await using var db = fx.NewDb();
        Assert.False(await db.Memberships.AnyAsync(m => m.UserId == tenant.Id && m.PlaceId == w.ProjectId));
    }

    [Fact]
    public async Task Switching_from_existing_buyer_keeps_the_claim()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, _) = await OwnerWithPrivateHomeAsync(w, "1203");
        using var o = As(owner);

        Assert.True((await o.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant)).Ok);
        await using var db = fx.NewDb();
        Assert.Equal(ClaimStatus.Accepted, (await db.UnitClaims.SingleAsync(c => c.UserId == owner.Id)).Status);
        Assert.NotNull(await o.Home.GetAsync(homeId));
        Assert.Null(await TenantUnitOfAsync(owner, w.ProjectId));
    }

    [Fact]
    public async Task A_tenants_flat_number_is_in_no_read_model()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, slug) = await OwnerWithPrivateHomeAsync(w, "1403");
        using (var o = As(owner)) Assert.True((await o.Home.PublishAsync(homeId)).Ok);
        var tenant = await NewUserAsync();
        using (var t = As(tenant))
        {
            var joined = await t.Members.JoinAsync(w.ProjectId, MembershipRole.Tenant, await UnitAsync(w.ProjectId, "1403"));
            Assert.True(joined.Ok, joined.Error);
            Assert.DoesNotContain("1403", JsonSerializer.Serialize(joined), StringComparison.Ordinal);
            var changed = await t.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant, await UnitAsync(w.ProjectId, "1404"));
            Assert.DoesNotContain("1404", JsonSerializer.Serialize(changed), StringComparison.Ordinal);
        }

        var outputs = new List<object>();
        foreach (var viewer in new User?[] { null, tenant, owner })
        {
            using var s = As(viewer);
            outputs.Add(await s.Places.FindAsync(slug));
            outputs.Add(await s.Places.FindAsync(w.Slug));
            outputs.Add(await s.Places.GetChatAsync(homeId, "main"));
            outputs.Add(await s.Places.GetPeopleAsync(homeId));
            outputs.Add(await s.Places.GetPeopleAsync(w.ProjectId));
            outputs.Add(await s.Places.GetUnitsAsync(w.ProjectId));
            outputs.Add(await s.Members.GetAccessAsync(w.ProjectId));
            outputs.Add(await s.Members.GetAccessAsync(homeId));
            outputs.Add(await s.Feed.GetFeedAsync(new FeedQuery()));
            outputs.Add(await s.Feed.GetFeedAsync(new FeedQuery(Kind: FeedKind.Homes)));
            outputs.Add(await s.Profile.GetMyPagesAsync());
            outputs.Add(await s.Profile.GetMyPendingClaimsAsync());
            outputs.Add(await s.Home.GetClaimRequestsAsync());
            outputs.Add((object?)await s.Profile.GetAsync() ?? "none");
        }
        var json = Timestamp().Replace(JsonSerializer.Serialize(outputs), "\"<time>\"");
        Assert.DoesNotContain("1403", json, StringComparison.Ordinal);
        Assert.DoesNotContain("1404", json, StringComparison.Ordinal);
        Assert.DoesNotContain("UnitNo", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UnitId", json, StringComparison.OrdinalIgnoreCase);
    }
}
