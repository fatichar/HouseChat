using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HouseChat.Domain;
using HouseChat.Ui;
using HouseChat.Ui.Services;
using HouseChat.Web.Admin;
using HouseChat.Web.Auth;
using HouseChat.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data.Tests;

/// <summary>A fixed signed-in member (or nobody) for services under test.</summary>
internal sealed class FixedUser(long? id) : ICurrentUser
{
    public ValueTask<long?> GetUserIdAsync() => ValueTask.FromResult(id);
}

/// <summary>Profile, membership, home page records, discussion writes and the live event bus.</summary>
public sealed partial class WriteTests(PostgresFixture fx) : IClassFixture<PostgresFixture>, IDisposable
{
    private PostgresFixture Fx => fx;
    private static int _seq;
    private static string Unique(string s) => $"{s}{Interlocked.Increment(ref _seq)}";

    private readonly string _mediaDir = Path.Combine(Path.GetTempPath(), "hc-write-tests-" + Guid.NewGuid().ToString("N"));
    private MediaStore? _media;
    private MediaStore Media => _media ??= new MediaStore(_mediaDir);
    private readonly PlaceEventBus _bus = new();

    public void Dispose()
    {
        if (Directory.Exists(_mediaDir)) Directory.Delete(_mediaDir, recursive: true);
    }

    /// <summary>One signed-in member (or nobody) with their own database context, like one request.</summary>
    private sealed class Actor : IDisposable
    {
        public Actor(WriteTests t, long? id, IPostingPolicy? policy = null)
        {
            Id = id;
            Db = t.Fx.NewDb();
            var me = new FixedUser(id);
            Places = new PlaceService(Db, me);
            Feed = new FeedService(Db, me);
            Policy = policy ?? t.Fx.NewPolicy();
            Members = new MembershipService(Db, me, Policy);
            Home = new HomeService(Db, me, t.Media);
            Talk = new DiscussionService(Db, me, t._bus, t.Media, Places, Policy);
            Petitions = new PetitionService(Db, me, t._bus, Policy);
            Profile = new ProfileService(Db, me);
        }

        public long? Id { get; }
        public HouseChatDb Db { get; }
        public PlaceService Places { get; }
        public FeedService Feed { get; }
        public MembershipService Members { get; }
        public HomeService Home { get; }
        public DiscussionService Talk { get; }
        public ProfileService Profile { get; }
        public IPostingPolicy Policy { get; }
        public PetitionService Petitions { get; }
        public void Dispose() => Db.Dispose();
    }

    private Actor As(User? user, IPostingPolicy? policy = null) => new(this, user?.Id, policy);

    private async Task<User> NewUserAsync(string? name = null)
    {
        await using var db = fx.NewDb();
        var n = Interlocked.Increment(ref _seq);
        var user = new User { FirebaseUid = $"test:write-{n}-{Guid.NewGuid():N}", Handle = LetterHandle(), DisplayName = name ?? $"Member {n}" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>
    /// A unique handle with no digits, so the flat-number privacy checks (which search serialised models for numbers
    /// like "1403") can't be tripped by a random handle that happens to contain one.
    /// </summary>
    private static string LetterHandle() =>
        "w" + string.Concat(Guid.NewGuid().ToString("N").Select(c => char.IsDigit(c) ? (char)('g' + (c - '0')) : c))[..19];

    private sealed record World(long ProjectId, string Slug, string Other, long OtherProjectId);

    /// <summary>A project with tower C (floors 11 to 14, flats 1101..1404, 3 BHK) and a second project with its own flats.</summary>
    private async Task<World> NewWorldAsync()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var loc = Unique("writeville");
        Assert.Null(await admin.AddLocalityAsync(loc, "Pune"));
        var localityId = await db.Localities.Where(l => l.Slug == loc).Select(l => l.Id).SingleAsync();
        var one = await admin.SaveProjectAsync(new ProjectForm { Name = Unique("Write Heights "), LocalityId = localityId });
        var two = await admin.SaveProjectAsync(new ProjectForm { Name = Unique("Other Towers "), LocalityId = localityId });
        Assert.True(one.Ok && two.Ok, one.Error ?? two.Error);
        Assert.True((await admin.GenerateUnitsAsync(one.Id!.Value, new UnitGeneratorForm { Tower = "C", FloorFrom = 11, FloorTo = 14, FlatsPerFloor = 4, Config = "3 BHK" })).Ok);
        Assert.True((await admin.GenerateUnitsAsync(two.Id!.Value, new UnitGeneratorForm { Tower = "A", FloorFrom = 1, FloorTo = 2, FlatsPerFloor = 2 })).Ok);
        return new World(one.Id.Value, one.Slug!, two.Slug!, two.Id.Value);
    }

    private async Task<long> UnitAsync(long projectId, string flat)
    {
        await using var db = fx.NewDb();
        return await db.ProjectUnits.Where(u => u.ProjectId == projectId && u.UnitNoPrivate == flat).Select(u => u.Id).SingleAsync();
    }

    private async Task<(User Owner, long HomeId, string HomeSlug)> OwnerWithPrivateHomeAsync(World w, string flat = "1203")
    {
        var owner = await NewUserAsync();
        using var a = As(owner);
        var joined = await a.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, await UnitAsync(w.ProjectId, flat));
        Assert.True(joined.Ok, joined.Error);
        var home = await a.Db.Places.SingleAsync(p => p.PublicSlug == joined.Value!.HomeSlug);
        return (owner, home.Id, home.PublicSlug);
    }

    /// <summary>A second buyer claims the same flat and the first owner accepts, so both share the page.</summary>
    private async Task<User> CoOwnerAsync(World w, User owner, string flat = "1203")
    {
        var co = await NewUserAsync();
        using (var c = As(co))
        {
            var joined = await c.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, await UnitAsync(w.ProjectId, flat));
            Assert.True(joined.Ok && joined.Value!.ClaimPending, joined.Error);
        }
        await using var db = fx.NewDb();
        var homeId = await db.ProjectUnits.Where(u => u.ProjectId == w.ProjectId && u.UnitNoPrivate == flat).Select(u => u.HomePlaceId!.Value).SingleAsync();
        using var o = As(owner);
        Assert.True((await o.Home.AcceptClaimAsync(homeId, co.Id)).Ok);
        return co;
    }

    private async Task<User> MemberAsync(long placeId, MembershipRole role = MembershipRole.Buyer)
    {
        var user = await NewUserAsync();
        using var a = As(user);
        Assert.True((await a.Members.JoinAsync(placeId, role)).Ok);
        return user;
    }

    private static byte[] Jpeg(string? exif = null)
    {
        using var ms = new MemoryStream();
        ms.Write([0xFF, 0xD8]);
        if (exif is not null)
        {
            var payload = Encoding.ASCII.GetBytes("Exif\0\0" + exif);
            var len = payload.Length + 2;
            ms.Write([0xFF, 0xE1, (byte)(len >> 8), (byte)len]);
            ms.Write(payload);
        }
        ms.Write([0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00, 0xFF, 0xD9]);
        return ms.ToArray();
    }

    private static PhotoUpload Photo(string? exif = null) => new(new MemoryStream(Jpeg(exif)));

    private static readonly string[] FourPhotoMarkers = ["a", "b", "c", "d"];

    // ---------- profile ----------

    [Fact]
    public async Task Display_name_is_trimmed_validated_and_not_unique()
    {
        var first = await NewUserAsync("Original Name");
        var second = await NewUserAsync();
        using var a = As(first);
        Assert.Equal("Original Name", (await a.Profile.GetAsync())!.DisplayName);

        Assert.True((await a.Profile.SetDisplayNameAsync("  Anita Rao  ")).Ok);
        Assert.Equal("Anita Rao", (await a.Profile.GetAsync())!.DisplayName);

        Assert.Equal(WriteStatus.Invalid, (await a.Profile.SetDisplayNameAsync("   ")).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Profile.SetDisplayNameAsync(new string('x', 41))).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Profile.SetDisplayNameAsync("bad\nname")).Status);
        Assert.True((await a.Profile.SetDisplayNameAsync(new string('x', 40))).Ok);

        using var b = As(second);
        Assert.True((await b.Profile.SetDisplayNameAsync("Anita Rao")).Ok); // not unique
        using var nobody = As(null);
        Assert.Equal(WriteStatus.NotSignedIn, (await nobody.Profile.SetDisplayNameAsync("Ghost")).Status);
        Assert.Null(await nobody.Profile.GetAsync());
    }

    [Fact]
    public async Task Signing_in_again_does_not_overwrite_an_edited_name()
    {
        await using var db = fx.NewDb();
        var uid = $"test:signin-{Guid.NewGuid():N}";
        var created = await AuthEndpoints.UpsertAsync(db, uid, "Google Name", moderator: false, default);
        Assert.Equal("Google Name", created.DisplayName);

        using var a = As(created);
        Assert.True((await a.Profile.SetDisplayNameAsync("My Own Name")).Ok);

        await using var db2 = fx.NewDb();
        var again = await AuthEndpoints.UpsertAsync(db2, uid, "Google Name", moderator: false, default);
        Assert.Equal(created.Id, again.Id);
        Assert.Equal("My Own Name", again.DisplayName);
    }

    [Fact]
    public void The_local_user_id_comes_from_the_cookie_claim()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(HcClaims.UserId, "42")], "cookie"));
        Assert.Equal(42, ClaimsCurrentUser.FromPrincipal(principal));
        Assert.Null(ClaimsCurrentUser.FromPrincipal(new ClaimsPrincipal(new ClaimsIdentity([new Claim(HcClaims.UserId, "42")])))); // not authenticated
        Assert.Null(ClaimsCurrentUser.FromPrincipal(new ClaimsPrincipal(new ClaimsIdentity([new Claim(HcClaims.UserId, "x")], "cookie"))));
        Assert.Null(ClaimsCurrentUser.FromPrincipal(null));
    }

    // ---------- membership ----------

    [Theory]
    [InlineData(MembershipRole.Buyer)]
    [InlineData(MembershipRole.Prospect)]
    [InlineData(MembershipRole.Tenant)]
    [InlineData(MembershipRole.BuilderRep)]
    [InlineData(MembershipRole.Finance)]
    [InlineData(MembershipRole.Broker)]
    public async Task Anyone_can_join_with_any_of_the_six_roles(MembershipRole role)
    {
        var w = await NewWorldAsync();
        var user = await NewUserAsync();
        using var a = As(user);

        var joined = await a.Members.JoinAsync(w.ProjectId, role);
        Assert.True(joined.Ok, joined.Error);
        Assert.False(joined.Value!.ClaimedUnit);
        Assert.Null(joined.Value.HomeSlug);
        Assert.Equal(role, (await a.Db.Memberships.SingleAsync(m => m.UserId == user.Id && m.PlaceId == w.ProjectId)).Role);
        var access = await a.Members.GetAccessAsync(w.ProjectId);
        Assert.Equal(new PlaceAccess(true, role, false, true, true), access with { Topics = null, CanStartPetition = false });
        Assert.NotNull(access.Topics);

        Assert.Equal(WriteStatus.Conflict, (await a.Members.JoinAsync(w.ProjectId, role)).Status);
    }

    [Fact]
    public async Task Role_can_change_and_a_member_can_leave()
    {
        var w = await NewWorldAsync();
        var user = await MemberAsync(w.ProjectId);
        using var a = As(user);

        Assert.True((await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant)).Ok);
        Assert.Equal(MembershipRole.Tenant, (await a.Db.Memberships.AsNoTracking().SingleAsync(m => m.UserId == user.Id && m.PlaceId == w.ProjectId)).Role);
        Assert.True((await a.Members.LeaveAsync(w.ProjectId)).Ok);
        Assert.Equal(WriteStatus.NotMember, (await a.Members.LeaveAsync(w.ProjectId)).Status);
        Assert.Equal(WriteStatus.NotMember, (await a.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Buyer)).Status);

        using var nobody = As(null);
        Assert.Equal(WriteStatus.NotSignedIn, (await nobody.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer)).Status);
    }

    [Fact]
    public async Task A_buyer_with_a_unit_gets_a_private_home_page_and_is_a_member_of_it()
    {
        var w = await NewWorldAsync();
        var buyer = await NewUserAsync();
        using var a = As(buyer);
        var unitId = await UnitAsync(w.ProjectId, "1203");

        var joined = await a.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, unitId);
        Assert.True(joined.Ok, joined.Error);
        var result = joined.Value!;
        Assert.True(result.ClaimedUnit);
        Assert.True(result.HomePageCreated);
        Assert.False(result.HomePagePublished);
        Assert.DoesNotContain("1203", result.HomeSlug, StringComparison.Ordinal);

        var home = await a.Db.Places.SingleAsync(p => p.PublicSlug == result.HomeSlug);
        Assert.False(home.IsPublished);
        Assert.Equal(PlaceKind.Property, home.Kind);
        Assert.Equal(w.ProjectId, home.ParentId);
        Assert.Equal("1203", home.UnitNoPrivate);
        Assert.Equal(12, home.Floor);
        Assert.Equal("3 BHK", home.Config);
        Assert.Equal("Tower C · floor 12 · 3 BHK", home.DisplayName);
        Assert.Equal(home.Id, (await a.Db.ProjectUnits.SingleAsync(u => u.Id == unitId)).HomePlaceId);
        Assert.True(await a.Db.UnitClaims.AnyAsync(c => c.UnitId == unitId && c.UserId == buyer.Id));
        Assert.Equal(MembershipRole.Buyer, (await a.Db.Memberships.SingleAsync(m => m.UserId == buyer.Id && m.PlaceId == home.Id)).Role);

        // The claimant sees it, and the page says it is private.
        var detail = (await a.Places.FindAsync(home.PublicSlug)).Place;
        Assert.NotNull(detail);
        Assert.False(detail!.IsPublished);
        var access = await a.Members.GetAccessAsync(home.Id);
        Assert.True(access.IsClaimant);
        Assert.False(access.IsPublished);
        Assert.False(access.CanPost);
    }

    [Fact]
    public async Task The_first_claim_is_accepted_at_once_and_a_second_one_waits_for_an_owner()
    {
        var w = await NewWorldAsync();
        var (first, homeId, homeSlug) = await OwnerWithPrivateHomeAsync(w);
        var unitId = await UnitAsync(w.ProjectId, "1203");
        await using (var db = fx.NewDb())
        {
            var claim = await db.UnitClaims.SingleAsync(c => c.UnitId == unitId && c.UserId == first.Id);
            Assert.Equal(ClaimStatus.Accepted, claim.Status);
        }

        var second = await NewUserAsync("Rohan Mehta");
        using var b = As(second);
        var joined = await b.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, unitId);
        Assert.True(joined.Ok, joined.Error);
        Assert.True(joined.Value!.ClaimedUnit);
        Assert.True(joined.Value.ClaimPending);
        Assert.False(joined.Value.HomePageCreated);
        Assert.Null(joined.Value.HomeSlug); // no way into the page yet
        Assert.Equal(ClaimStatus.Pending, (await b.Db.UnitClaims.AsNoTracking().SingleAsync(c => c.UnitId == unitId && c.UserId == second.Id)).Status);
        Assert.False(await b.Db.Memberships.AnyAsync(m => m.UserId == second.Id && m.PlaceId == homeId));
        Assert.Equal(1, await b.Db.Places.CountAsync(p => p.ParentId == w.ProjectId && p.Kind == PlaceKind.Property));

        // Nothing of the private page, and the access says "not a claimant".
        Assert.Null((await b.Places.FindAsync(homeSlug)).Place);
        Assert.False((await b.Members.GetAccessAsync(homeId)).IsClaimant);
        Assert.Null(await b.Home.GetAsync(homeId));
        Assert.DoesNotContain(await b.Profile.GetMyPagesAsync(), p => p.IsHome);
        var waiting = Assert.Single(await b.Profile.GetMyPendingClaimsAsync());
        Assert.Equal(unitId, waiting.UnitId);
        Assert.Equal("Tower C · floor 12 · 3 BHK", waiting.FlatLabel);
        Assert.Contains(await b.Members.GetUnitChoicesAsync(w.ProjectId), c => c.UnitId == unitId && c.Mine);
        Assert.Equal(WriteStatus.Conflict, (await b.Members.AddUnitAsync(w.ProjectId, unitId)).Status);

        // The owner sees the request and who is asking; the requester has nothing to decide.
        using var a = As(first);
        Assert.Equal(0, (await a.Home.GetAsync(homeId))!.CoClaimants);
        var request = Assert.Single(await a.Home.GetClaimRequestsAsync(homeId));
        Assert.Equal(("Rohan Mehta", MembershipRole.Buyer, second.Id), (request.DisplayName, request.Role, request.UserId));
        Assert.Single(await a.Home.GetClaimRequestsAsync());
        Assert.Empty(await b.Home.GetClaimRequestsAsync());
        Assert.Empty(await b.Home.GetClaimRequestsAsync(homeId));
    }

    [Fact]
    public async Task A_pending_claimant_cannot_reach_the_private_record_or_change_the_page()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, slug) = await OwnerWithPrivateHomeAsync(w);
        using var o = As(owner);
        Assert.True((await o.Home.AddNoteAsync(homeId, "SECRETNOTE-gate-code")).Ok);
        var photo = (await o.Home.AddPhotoAsync(homeId, Photo())).Value!;
        var pending = await NewUserAsync();
        using var p = As(pending);
        Assert.True((await p.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, await UnitAsync(w.ProjectId, "1203"))).Value!.ClaimPending);

        Assert.Null(await p.Home.GetAsync(homeId));
        Assert.Equal(WriteStatus.NotFound, (await p.Home.PublishAsync(homeId)).Status);
        Assert.Equal(WriteStatus.NotFound, (await p.Home.UnpublishAsync(homeId)).Status);
        Assert.Equal(WriteStatus.NotFound, (await p.Home.SetFactsAsync(homeId, new HomeFacts("1 BHK", null, null, null))).Status);
        Assert.Equal(WriteStatus.NotFound, (await p.Home.AddNoteAsync(homeId, "mine now")).Status);
        Assert.Equal(WriteStatus.NotFound, (await p.Home.AddPhotoAsync(homeId, Photo())).Status);
        var noteId = (await o.Home.GetAsync(homeId))!.Notes.Single().Id;
        Assert.Equal(WriteStatus.NotFound, (await p.Home.EditNoteAsync(noteId, "x")).Status);
        Assert.Equal(WriteStatus.NotFound, (await p.Home.DeleteNoteAsync(noteId)).Status);
        Assert.Equal(WriteStatus.NotFound, (await p.Home.DeletePhotoAsync(photo.Id)).Status);
        Assert.Equal(WriteStatus.NotFound, (await p.Home.AcceptClaimAsync(homeId, pending.Id)).Status); // can't approve themselves
        Assert.Equal(WriteStatus.NotFound, (await p.Members.JoinAsync(homeId, MembershipRole.Buyer)).Status);
        Assert.Equal(WriteStatus.NotFound, (await p.Talk.PostAsync(new NewPost(homeId, null, PostKind.Comment, "hi"))).Status);

        Assert.False(await MediaEndpoints.MayViewPrivatePhotoAsync(p.Db, pending.Id, photo.Url, default));
        Assert.True(await MediaEndpoints.MayViewPrivatePhotoAsync(o.Db, owner.Id, photo.Url, default));

        // Even after the owner publishes the page, the notes and photos stay owners-only.
        Assert.True((await o.Home.PublishAsync(homeId)).Ok);
        Assert.Null(await p.Home.GetAsync(homeId));
        Assert.False(await MediaEndpoints.MayViewPrivatePhotoAsync(p.Db, pending.Id, photo.Url, default));
        var json = JsonSerializer.Serialize(new object[] { await p.Places.FindAsync(slug), await p.Places.GetChatAsync(homeId, "main"), await p.Places.GetPostsAsync(homeId), await p.Profile.GetMyPagesAsync() });
        Assert.DoesNotContain("SECRETNOTE", json, StringComparison.Ordinal);
        Assert.DoesNotContain("private-media", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accepting_a_claim_gives_access_and_a_membership_of_the_home_page()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, slug) = await OwnerWithPrivateHomeAsync(w);
        using var o = As(owner);
        Assert.True((await o.Home.AddNoteAsync(homeId, "Shared note")).Ok);
        var other = await NewUserAsync();
        using var b = As(other);
        Assert.True((await b.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, await UnitAsync(w.ProjectId, "1203"))).Value!.ClaimPending);

        Assert.True((await o.Home.AcceptClaimAsync(homeId, other.Id)).Ok);
        Assert.Empty(await o.Home.GetClaimRequestsAsync(homeId));
        Assert.Equal(WriteStatus.NotFound, (await o.Home.AcceptClaimAsync(homeId, other.Id)).Status); // already decided
        Assert.Equal(WriteStatus.NotFound, (await o.Home.DeclineClaimAsync(homeId, other.Id)).Status);

        await using var db = fx.NewDb();
        var claim = await db.UnitClaims.SingleAsync(c => c.UserId == other.Id);
        Assert.Equal(ClaimStatus.Accepted, claim.Status);
        Assert.Equal(owner.Id, claim.DecidedById);
        Assert.NotNull(claim.DecidedAt);
        Assert.Equal(MembershipRole.Buyer, (await db.Memberships.SingleAsync(m => m.UserId == other.Id && m.PlaceId == homeId)).Role);

        using var b2 = As(other); // a new request
        Assert.NotNull((await b2.Places.FindAsync(slug)).Place);
        Assert.True((await b2.Members.GetAccessAsync(homeId)).IsClaimant);
        Assert.Equal("Shared note", (await b2.Home.GetAsync(homeId))!.Notes.Single().Body);
        Assert.Equal(1, (await b2.Home.GetAsync(homeId))!.CoClaimants);
        Assert.Empty(await b2.Profile.GetMyPendingClaimsAsync());
        Assert.Contains(await b2.Profile.GetMyPagesAsync(), p => p.IsHome && p.Slug == slug);
        Assert.True((await b2.Home.PublishAsync(homeId)).Ok);
    }

    [Fact]
    public async Task Declining_a_claim_denies_access_and_the_person_can_ask_again()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, slug) = await OwnerWithPrivateHomeAsync(w);
        var other = await NewUserAsync();
        var unitId = await UnitAsync(w.ProjectId, "1203");
        using var o = As(owner);
        using (var b = As(other)) Assert.True((await b.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, unitId)).Value!.ClaimPending);

        Assert.True((await o.Home.DeclineClaimAsync(homeId, other.Id)).Ok);
        using var b2 = As(other);
        Assert.Equal(ClaimStatus.Declined, (await b2.Db.UnitClaims.SingleAsync(c => c.UserId == other.Id)).Status);
        Assert.Null((await b2.Places.FindAsync(slug)).Place);
        Assert.False((await b2.Members.GetAccessAsync(homeId)).IsClaimant);
        Assert.False(await b2.Db.Memberships.AnyAsync(m => m.UserId == other.Id && m.PlaceId == homeId));
        Assert.Empty(await b2.Profile.GetMyPendingClaimsAsync());
        Assert.Empty(await o.Home.GetClaimRequestsAsync());
        Assert.Contains(await b2.Members.GetUnitChoicesAsync(w.ProjectId), c => c.UnitId == unitId && !c.Mine);
        Assert.Equal(WriteStatus.NotFound, (await b2.Members.WithdrawClaimAsync(unitId)).Status); // nothing waiting

        // Asking again makes it pending again, and the owner can accept this time.
        var again = await b2.Members.AddUnitAsync(w.ProjectId, unitId);
        Assert.True(again.Ok, again.Error);
        Assert.True(again.Value!.ClaimPending);
        var claim = await b2.Db.UnitClaims.AsNoTracking().SingleAsync(c => c.UserId == other.Id);
        Assert.Equal(ClaimStatus.Pending, claim.Status);
        Assert.Null(claim.DecidedAt);
        Assert.Single(await o.Home.GetClaimRequestsAsync(homeId));
        Assert.True((await o.Home.AcceptClaimAsync(homeId, other.Id)).Ok);
    }

    [Fact]
    public async Task A_requester_can_withdraw_a_pending_claim_but_not_an_accepted_one()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, _) = await OwnerWithPrivateHomeAsync(w);
        var unitId = await UnitAsync(w.ProjectId, "1203");
        var other = await NewUserAsync();
        using var b = As(other);
        Assert.True((await b.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, unitId)).Value!.ClaimPending);

        Assert.True((await b.Members.WithdrawClaimAsync(unitId)).Ok);
        Assert.False(await b.Db.UnitClaims.AnyAsync(c => c.UserId == other.Id));
        Assert.Empty(await b.Profile.GetMyPendingClaimsAsync());
        using var o = As(owner);
        Assert.Empty(await o.Home.GetClaimRequestsAsync());
        Assert.Equal(WriteStatus.NotFound, (await o.Home.AcceptClaimAsync(homeId, other.Id)).Status);
        Assert.Equal(WriteStatus.NotFound, (await b.Members.WithdrawClaimAsync(unitId)).Status);

        // An owner can't "withdraw" their accepted claim, and nobody can withdraw someone else's.
        Assert.Equal(WriteStatus.NotFound, (await o.Members.WithdrawClaimAsync(unitId)).Status);
        Assert.True(await o.Db.UnitClaims.AnyAsync(c => c.UserId == owner.Id && c.Status == ClaimStatus.Accepted));
        using (var c = As(other)) Assert.True((await c.Members.AddUnitAsync(w.ProjectId, unitId)).Value!.ClaimPending);
        using var third = As(await NewUserAsync());
        Assert.Equal(WriteStatus.NotFound, (await third.Members.WithdrawClaimAsync(unitId)).Status);
        Assert.Equal(WriteStatus.NotSignedIn, (await As(null).Members.WithdrawClaimAsync(unitId)).Status);
    }

    [Fact]
    public async Task Only_an_accepted_owner_can_decide_and_a_stranger_gets_not_found()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, _) = await OwnerWithPrivateHomeAsync(w);
        var other = await NewUserAsync();
        using (var b = As(other)) Assert.True((await b.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, await UnitAsync(w.ProjectId, "1203"))).Value!.ClaimPending);
        var stranger = await MemberAsync(w.ProjectId, MembershipRole.Buyer);

        using var s = As(stranger);
        Assert.Equal(WriteStatus.NotFound, (await s.Home.AcceptClaimAsync(homeId, other.Id)).Status);
        Assert.Equal(WriteStatus.NotFound, (await s.Home.DeclineClaimAsync(homeId, other.Id)).Status);
        Assert.Empty(await s.Home.GetClaimRequestsAsync(homeId));
        Assert.Equal(WriteStatus.NotSignedIn, (await As(null).Home.AcceptClaimAsync(homeId, other.Id)).Status);
        using var o = As(owner);
        Assert.Single(await o.Home.GetClaimRequestsAsync(homeId));
    }

    [Fact]
    public async Task A_moderator_sees_owners_and_pending_claimants_and_can_accept_or_decline()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, _) = await OwnerWithPrivateHomeAsync(w);
        var unitId = await UnitAsync(w.ProjectId, "1203");
        var one = await NewUserAsync("Pending One");
        var two = await NewUserAsync("Pending Two");
        foreach (var u in new[] { one, two })
            using (var b = As(u)) Assert.True((await b.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, unitId)).Value!.ClaimPending);

        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var row = (await admin.ListUnitsAsync(w.ProjectId)).SelectMany(t => t.Units).Single(u => u.Id == unitId);
        Assert.Equal(1, row.Claims);
        Assert.Equal(owner.DisplayName, Assert.Single(row.Accepted!).Name);
        Assert.Equal(["Pending One", "Pending Two"], row.Pending!.Select(c => c.Name).Order().ToArray());
        Assert.NotNull(await admin.DeleteUnitAsync(unitId));

        Assert.Null(await admin.DecideClaimAsync(unitId, one.Id, accept: true));
        Assert.Null(await admin.DecideClaimAsync(unitId, two.Id, accept: false));
        Assert.NotNull(await admin.DecideClaimAsync(unitId, two.Id, accept: true)); // already declined
        Assert.NotNull(await admin.DecideClaimAsync(unitId, one.Id, accept: false)); // already accepted

        var after = (await admin.ListUnitsAsync(w.ProjectId)).SelectMany(t => t.Units).Single(u => u.Id == unitId);
        Assert.Equal(2, after.Claims);
        Assert.Empty(after.Pending!);
        Assert.Equal(new[] { "Pending One", owner.DisplayName }.Order(), after.Accepted!.Select(c => c.Name).Order());
        using var a = As(one);
        Assert.True((await a.Members.GetAccessAsync(homeId)).IsClaimant);
        Assert.True(await a.Db.Memberships.AnyAsync(m => m.UserId == one.Id && m.PlaceId == homeId));
        using var d = As(two);
        Assert.False((await d.Members.GetAccessAsync(homeId)).IsClaimant);
    }

    [Fact]
    public async Task Two_first_claims_at_once_cannot_both_be_accepted()
    {
        var w = await NewWorldAsync();
        var unitId = await UnitAsync(w.ProjectId, "1301");
        var users = new[] { await NewUserAsync(), await NewUserAsync(), await NewUserAsync() };
        await Task.WhenAll(users.Select(async u =>
        {
            using var a = As(u);
            Assert.True((await a.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, unitId)).Ok);
        }));
        await using var db = fx.NewDb();
        var claims = await db.UnitClaims.Where(c => c.UnitId == unitId).ToListAsync();
        Assert.Equal(3, claims.Count);
        Assert.Equal(1, claims.Count(c => c.Status == ClaimStatus.Accepted));
        Assert.Equal(2, claims.Count(c => c.Status == ClaimStatus.Pending));
    }

    [Fact]
    public async Task Only_existing_buyers_and_tenants_may_give_a_unit()
    {
        var w = await NewWorldAsync();
        var unitId = await UnitAsync(w.ProjectId, "1101");
        foreach (var role in new[] { MembershipRole.Prospect, MembershipRole.BuilderRep, MembershipRole.Finance, MembershipRole.Broker })
        {
            var user = await NewUserAsync();
            using var a = As(user);
            var joined = await a.Members.JoinAsync(w.ProjectId, role, unitId);
            Assert.Equal(WriteStatus.Invalid, joined.Status);
            Assert.False(await a.Db.Memberships.AnyAsync(m => m.UserId == user.Id));
        }

        // Adding a flat later (a claim) is for existing buyers only; a tenant's flat is given when joining or changing role.
        var tenant = await MemberAsync(w.ProjectId, MembershipRole.Tenant);
        using var t = As(tenant);
        Assert.Equal(WriteStatus.Forbidden, (await t.Members.AddUnitAsync(w.ProjectId, unitId)).Status);
        Assert.False(await t.Db.Places.AnyAsync(p => p.ParentId == w.ProjectId && p.Kind == PlaceKind.Property));
    }

    [Fact]
    public async Task A_unit_from_another_project_is_refused()
    {
        var w = await NewWorldAsync();
        var foreign = await UnitAsync(w.OtherProjectId, "101");
        var user = await NewUserAsync();
        using var a = As(user);

        Assert.Equal(WriteStatus.Invalid, (await a.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, foreign)).Status);
        Assert.False(await a.Db.Memberships.AnyAsync(m => m.UserId == user.Id)); // nothing half done
        Assert.Equal(WriteStatus.Invalid, (await a.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, 987654321)).Status);
    }

    [Fact]
    public async Task A_buyer_can_add_their_flat_later_and_the_claim_survives_leaving_the_project()
    {
        var w = await NewWorldAsync();
        var buyer = await MemberAsync(w.ProjectId, MembershipRole.Buyer);
        using var a = As(buyer);
        var page = (await a.Profile.GetMyPagesAsync()).Single();
        Assert.True(page.CanAddUnit);

        var unitId = await UnitAsync(w.ProjectId, "1402");
        var added = await a.Members.AddUnitAsync(w.ProjectId, unitId);
        Assert.True(added.Ok, added.Error);
        Assert.True(added.Value!.HomePageCreated);
        Assert.Equal(WriteStatus.Conflict, (await a.Members.AddUnitAsync(w.ProjectId, unitId)).Status);

        var pages = await a.Profile.GetMyPagesAsync();
        Assert.Equal(2, pages.Count);
        Assert.All(pages, p => Assert.False(p.CanAddUnit));
        var home = pages.Single(p => p.IsHome);
        Assert.Equal(false, home.IsPublished);
        Assert.Equal(MembershipRole.Buyer, home.Role);

        // Leaving the project leaves the claim, and the home page, alone.
        Assert.True((await a.Members.LeaveAsync(w.ProjectId)).Ok);
        Assert.True(await a.Db.UnitClaims.AnyAsync(c => c.UnitId == unitId && c.UserId == buyer.Id));
        var after = await a.Profile.GetMyPagesAsync();
        Assert.Equal(home.Slug, after.Single().Slug);
        Assert.NotNull((await a.Places.FindAsync(home.Slug)).Place);
        // Rejoining the project with the same flat reuses the page.
        var rejoined = await a.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, unitId);
        Assert.True(rejoined.Ok);
        Assert.False(rejoined.Value!.HomePageCreated);
        Assert.Equal(home.Slug, rejoined.Value.HomeSlug);
    }

    [Fact]
    public async Task The_unit_picker_lists_flats_only_for_signed_in_members()
    {
        var w = await NewWorldAsync();
        var user = await NewUserAsync();
        using var a = As(user);
        var choices = await a.Members.GetUnitChoicesAsync(w.ProjectId);
        Assert.Equal(16, choices.Count);
        Assert.Contains(choices, c => c.FlatNo == "1203" && c.Tower == "C" && c.Floor == 12 && !c.Mine);
        Assert.True((await a.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, choices.Single(c => c.FlatNo == "1203").UnitId)).Ok);
        Assert.Contains(await a.Members.GetUnitChoicesAsync(w.ProjectId), c => c.FlatNo == "1203" && c.Mine);

        using var nobody = As(null);
        Assert.Empty(await nobody.Members.GetUnitChoicesAsync(w.ProjectId));
    }

    // ---------- private home pages: visibility, publishing, the record ----------

    [Fact]
    public async Task A_private_home_page_is_invisible_and_closed_to_everyone_but_its_claimants()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, slug) = await OwnerWithPrivateHomeAsync(w);
        var stranger = await MemberAsync(w.ProjectId);

        foreach (var viewer in new User?[] { null, stranger })
        {
            using var s = As(viewer);
            Assert.Null((await s.Places.FindAsync(slug)).Place);
            Assert.Empty(await s.Places.GetChatAsync(homeId, "main"));
            Assert.Empty(await s.Places.GetPostsAsync(homeId));
            Assert.Empty((await s.Places.GetPeopleAsync(homeId)).Roles);
            Assert.DoesNotContain(await s.Places.GetUnitsAsync(w.ProjectId), u => u.Slug == slug);
            Assert.DoesNotContain((await s.Feed.GetFeedAsync(new FeedQuery(Kind: FeedKind.Homes))).Items, c => c.Slug == slug);
            Assert.Equal(PlaceAccess.None.IsPublished, (await s.Members.GetAccessAsync(homeId)).IsPublished);
        }

        using var st = As(stranger);
        Assert.Equal(WriteStatus.NotFound, (await st.Talk.PostAsync(new NewPost(homeId, null, PostKind.Comment, "hello"))).Status);
        Assert.Equal(WriteStatus.NotFound, (await st.Members.JoinAsync(homeId, MembershipRole.Prospect)).Status);
        Assert.Equal(WriteStatus.NotFound, (await st.Home.PublishAsync(homeId)).Status);
        Assert.Null(await st.Home.GetAsync(homeId));
        Assert.Equal(WriteStatus.NotFound, (await st.Home.AddNoteAsync(homeId, "mine now")).Status);
        Assert.Equal(WriteStatus.NotFound, (await st.Home.AddPhotoAsync(homeId, Photo())).Status);

        // The claimant sees it everywhere, but the discussion is closed while it is private.
        using var o = As(owner);
        Assert.NotNull((await o.Places.FindAsync(slug)).Place);
        Assert.Contains((await o.Feed.GetFeedAsync(new FeedQuery(Kind: FeedKind.Homes))).Items, c => c.Slug == slug);
        Assert.Contains(await o.Places.GetUnitsAsync(w.ProjectId), u => u.Slug == slug);
        Assert.Equal(WriteStatus.Forbidden, (await o.Talk.PostAsync(new NewPost(homeId, null, PostKind.Comment, "hello"))).Status);
    }

    [Fact]
    public async Task Publishing_makes_the_page_visible_in_the_feed_and_search_and_unpublishing_hides_it_and_its_posts()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, slug) = await OwnerWithPrivateHomeAsync(w);
        var co = await CoOwnerAsync(w, owner);
        var stranger = await NewUserAsync();

        using var o = As(owner);
        Assert.True((await o.Home.PublishAsync(homeId)).Ok);
        var record = (await o.Home.GetAsync(homeId))!;
        Assert.True(record.IsPublished);
        Assert.Equal(owner.DisplayName, record.PublishedBy);
        Assert.NotNull(record.PublishedAt);
        var row = await o.Db.Places.AsNoTracking().SingleAsync(p => p.Id == homeId);
        Assert.Equal(owner.Id, row.PublishedById);

        // The other claimant sees who published it.
        using (var c = As(co)) Assert.Equal(owner.DisplayName, (await c.Home.GetAsync(homeId))!.PublishedBy);

        using var s = As(stranger);
        Assert.NotNull((await s.Places.FindAsync(slug)).Place);
        Assert.Contains((await s.Feed.GetFeedAsync(new FeedQuery(Kind: FeedKind.Homes))).Items, x => x.Slug == slug);
        Assert.Contains((await s.Feed.GetFeedAsync(new FeedQuery("Tower C", FeedKind.Homes))).Items, x => x.Slug == slug);
        Assert.Contains(await s.Places.GetUnitsAsync(w.ProjectId), u => u.Slug == slug);
        Assert.Equal(WriteStatus.NotMember, (await s.Talk.PostAsync(new NewPost(homeId, null, PostKind.Comment, "hi"))).Status);

        var posted = await o.Talk.PostAsync(new NewPost(homeId, null, PostKind.Question, "Is the water supply steady?"));
        Assert.True(posted.Ok, posted.Error);
        Assert.Single(await s.Places.GetChatAsync(homeId, "main"));

        // Any claimant can make it private again; it vanishes for strangers along with its posts.
        using (var c = As(co)) Assert.True((await c.Home.UnpublishAsync(homeId)).Ok);
        Assert.Null((await s.Places.FindAsync(slug)).Place);
        Assert.Empty(await s.Places.GetChatAsync(homeId, "main"));
        Assert.DoesNotContain((await s.Feed.GetFeedAsync(new FeedQuery(Kind: FeedKind.Homes))).Items, x => x.Slug == slug);
        Assert.DoesNotContain(await s.Places.GetUnitsAsync(w.ProjectId), u => u.Slug == slug);
        using var o2 = As(owner); // a new request: the first context still holds the page as it was
        Assert.Null((await o2.Home.GetAsync(homeId))!.PublishedBy);
        Assert.Single(await o2.Places.GetChatAsync(homeId, "main")); // the claimants still see them

        // And it comes back, posts included.
        Assert.True((await o2.Home.PublishAsync(homeId)).Ok);
        Assert.Single(await s.Places.GetChatAsync(homeId, "main"));
    }

    [Fact]
    public async Task A_long_lived_context_sees_a_co_owners_publish_and_unpublish()
    {
        // An interactive session keeps one database context for as long as it is open. A co-owner's change made elsewhere
        // must still count: posting on a page they made private is refused, and publishing or unpublishing really saves.
        var w = await NewWorldAsync();
        var (owner, homeId, _) = await OwnerWithPrivateHomeAsync(w);
        var co = await CoOwnerAsync(w, owner);

        using var o = As(owner); // stays open throughout, like a circuit
        Assert.True((await o.Home.PublishAsync(homeId)).Ok);
        Assert.True((await o.Talk.PostAsync(new NewPost(homeId, null, PostKind.Comment, "while public"))).Ok);

        using (var c = As(co)) Assert.True((await c.Home.UnpublishAsync(homeId)).Ok);
        Assert.Equal(WriteStatus.Forbidden, (await o.Talk.PostAsync(new NewPost(homeId, null, PostKind.Comment, "after private"))).Status);
        Assert.False((await o.Home.GetAsync(homeId))!.IsPublished);

        Assert.True((await o.Home.PublishAsync(homeId)).Ok);
        Assert.True(await IsPublishedAsync());

        using (var c = As(co)) Assert.True((await c.Home.UnpublishAsync(homeId)).Ok);
        using (var c = As(co)) Assert.True((await c.Home.PublishAsync(homeId)).Ok);
        Assert.True((await o.Home.UnpublishAsync(homeId)).Ok);
        Assert.False(await IsPublishedAsync());

        // A role changed in another tab, then changed back here, is saved.
        Assert.True((await o.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant)).Ok);
        using (var other = As(owner)) Assert.True((await other.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Buyer)).Ok);
        Assert.True((await o.Members.ChangeRoleAsync(w.ProjectId, MembershipRole.Tenant)).Ok);
        await using var check = fx.NewDb();
        Assert.Equal(MembershipRole.Tenant, (await check.Memberships.SingleAsync(m => m.UserId == owner.Id && m.PlaceId == w.ProjectId)).Role);

        async Task<bool> IsPublishedAsync()
        {
            await using var db = fx.NewDb();
            return await db.Places.Where(p => p.Id == homeId).Select(p => p.IsPublished).SingleAsync();
        }
    }

    [Fact]
    public async Task Flat_facts_notes_and_photos_belong_to_claimants_only()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, slug) = await OwnerWithPrivateHomeAsync(w);
        var co = await CoOwnerAsync(w, owner);
        var stranger = await NewUserAsync();

        using var o = As(owner);
        Assert.True((await o.Home.SetFactsAsync(homeId, new HomeFacts("2 BHK", "1,050 sq ft", "East", 13))).Ok);
        Assert.Equal(WriteStatus.Invalid, (await o.Home.SetFactsAsync(homeId, new HomeFacts(null, null, null, 500))).Status);
        Assert.True((await o.Home.SetFactsAsync(homeId, new HomeFacts("2 BHK", "1,050 sq ft", "East", 13))).Ok);
        Assert.True((await o.Home.PublishAsync(homeId)).Ok);

        var detail = (await As(stranger).Places.FindAsync(slug)).Place!;
        Assert.Equal("Tower C · floor 13 · 2 BHK", detail.Title);
        var home = detail.Facts.Single(g => g.Name == FactGroups.Home);
        Assert.Contains(home.Facts, f => f.Key == "Carpet area" && f.Value == "1,050 sq ft" && f.Source == PlaceSource.User);
        Assert.Contains(home.Facts, f => f.Key == "Facing" && f.Value == "East");

        // Clearing a fact falls back to the unit list.
        Assert.True((await o.Home.SetFactsAsync(homeId, new HomeFacts(null, null, "East", null))).Ok);
        Assert.Equal("Tower C · floor 12 · 3 BHK", (await o.Home.GetAsync(homeId))!.Title);

        // Notes: any claimant writes; only the author edits or deletes.
        var note = await o.Home.AddNoteAsync(homeId, "  Loan EMI date: 5th  ");
        Assert.True(note.Ok);
        Assert.Equal("Loan EMI date: 5th", note.Value!.Body);
        Assert.Equal(WriteStatus.Invalid, (await o.Home.AddNoteAsync(homeId, " ")).Status);
        using var c2 = As(co);
        Assert.Contains((await c2.Home.GetAsync(homeId))!.Notes, n => n.Id == note.Value.Id && !n.Mine);
        Assert.Equal(WriteStatus.Forbidden, (await c2.Home.EditNoteAsync(note.Value.Id, "hijack")).Status);
        Assert.Equal(WriteStatus.Forbidden, (await c2.Home.DeleteNoteAsync(note.Value.Id)).Status);
        Assert.True((await o.Home.EditNoteAsync(note.Value.Id, "EMI date: 7th")).Ok);
        Assert.True((await o.Home.GetAsync(homeId))!.Notes.Single().Edited);
        using var st = As(stranger);
        Assert.Equal(WriteStatus.NotFound, (await st.Home.EditNoteAsync(note.Value.Id, "x")).Status);
        Assert.Equal(WriteStatus.NotFound, (await st.Home.DeleteNoteAsync(note.Value.Id)).Status);
        Assert.True((await o.Home.DeleteNoteAsync(note.Value.Id)).Ok);
        Assert.Empty((await o.Home.GetAsync(homeId))!.Notes);

        // Photos: stored privately, location data stripped, claimants only.
        var photo = await o.Home.AddPhotoAsync(homeId, Photo("GPSLATITUDE=18.5"));
        Assert.True(photo.Ok, photo.Error);
        Assert.StartsWith(MediaStore.PrivatePrefix, photo.Value!.Url, StringComparison.Ordinal);
        var name = photo.Value.Url[MediaStore.PrivatePrefix.Length..];
        Assert.Null(Media.PathFor(name)); // the public /media path can't reach it
        var path = Media.PrivatePathFor(name);
        Assert.NotNull(path);
        Assert.DoesNotContain("GPSLATITUDE", Encoding.ASCII.GetString(await File.ReadAllBytesAsync(path)), StringComparison.Ordinal);
        Assert.False((await c2.Home.GetAsync(homeId))!.Photos.Single().Mine);
        Assert.True((await o.Home.GetAsync(homeId))!.Photos.Single().Mine);
        Assert.Equal(WriteStatus.NotFound, (await st.Home.DeletePhotoAsync(photo.Value.Id)).Status);
        Assert.Equal(WriteStatus.Invalid, (await o.Home.AddPhotoAsync(homeId, new PhotoUpload(new MemoryStream("GIF89a"u8.ToArray())))).Status);
        // Like notes, a co-owner's photo is theirs to remove.
        Assert.Equal(WriteStatus.Forbidden, (await c2.Home.DeletePhotoAsync(photo.Value.Id)).Status);
        Assert.NotNull(Media.PrivatePathFor(name));
        Assert.True((await o.Home.DeletePhotoAsync(photo.Value.Id)).Ok);
        Assert.Null(Media.PrivatePathFor(name));
    }

    // ---------- discussion ----------

    [Fact]
    public async Task Posting_needs_a_membership_and_follows_the_topic_rules()
    {
        var w = await NewWorldAsync();
        var outsider = await NewUserAsync();
        using var o = As(outsider);
        Assert.Equal(WriteStatus.NotMember, (await o.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "hi"))).Status);
        using var nobody = As(null);
        Assert.Equal(WriteStatus.NotSignedIn, (await nobody.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "hi"))).Status);

        var member = await MemberAsync(w.ProjectId, MembershipRole.Tenant);
        using var m = As(member);
        var ok = await m.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "  Water pressure is low on top floors.  "));
        Assert.True(ok.Ok, ok.Error);
        Assert.Equal("Water pressure is low on top floors.", ok.Value!.Body);
        Assert.True(ok.Value.Mine);
        Assert.Equal(MembershipRole.Tenant, ok.Value.Author.Role);
        Assert.Contains(await m.Places.GetChatAsync(w.ProjectId, "house-hunters"), x => x.Id == ok.Value.Id);

        Assert.Equal(WriteStatus.Invalid, (await m.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, " "))).Status);
        Assert.Equal(WriteStatus.Invalid, (await m.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, new string('x', 2001)))).Status);
        Assert.Equal(WriteStatus.Invalid, (await m.Talk.PostAsync(new NewPost(w.ProjectId, "nope", PostKind.Comment, "hi"))).Status);
        Assert.Equal(WriteStatus.Invalid, (await m.Talk.PostAsync(new NewPost(w.ProjectId, "reviews", PostKind.Comment, "hi"))).Status);
        Assert.Equal(WriteStatus.Invalid, (await m.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Deal, "hi"))).Status);
        Assert.Equal(WriteStatus.Invalid, (await m.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Review, "hi"))).Status);
        Assert.True((await m.Talk.PostAsync(new NewPost(w.ProjectId, "deals", PostKind.Deal, "Modular kitchen, 20 flats"))).Ok);
        Assert.Equal(WriteStatus.NotFound, (await m.Talk.PostAsync(new NewPost(987654321, "house-hunters", PostKind.Comment, "hi"))).Status);
    }

    [Fact]
    public async Task Property_pages_take_tagged_posts_in_their_one_discussion()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, _) = await OwnerWithPrivateHomeAsync(w);
        using var o = As(owner);
        Assert.True((await o.Home.PublishAsync(homeId)).Ok);

        foreach (var kind in new[] { PostKind.Comment, PostKind.Question, PostKind.Update })
        {
            var r = await o.Talk.PostAsync(new NewPost(homeId, "ignored", kind, $"a {kind}"));
            Assert.True(r.Ok, r.Error);
            Assert.Equal(kind, r.Value!.Kind);
        }
        Assert.Equal(WriteStatus.Invalid, (await o.Talk.PostAsync(new NewPost(homeId, null, PostKind.Deal, "x"))).Status);
        Assert.Equal(3, (await o.Places.GetChatAsync(homeId, "main")).Count);
        Assert.Single(await o.Places.GetPostsAsync(homeId, kind: PostKind.Question));
    }

    [Fact]
    public async Task Replies_go_one_level_deep_and_quote_their_parent()
    {
        var w = await NewWorldAsync();
        var a = await MemberAsync(w.ProjectId);
        var b = await MemberAsync(w.ProjectId, MembershipRole.Tenant);
        using var ua = As(a);
        using var ub = As(b);
        var root = (await ua.Talk.PostAsync(new NewPost(w.ProjectId, "issues", PostKind.Comment, "Lift 2 is stuck again"))).Value!;

        var reply = await ub.Talk.ReplyAsync(new NewReply(root.Id, "Same here since morning"));
        Assert.True(reply.Ok, reply.Error);
        Assert.Equal(root.Id, reply.Value!.ParentId);
        Assert.StartsWith("Lift 2", reply.Value.Quote!.Body, StringComparison.Ordinal);
        Assert.Contains(await ub.Places.GetChatAsync(w.ProjectId, "issues"), m => m.Id == reply.Value.Id);
        Assert.Single((await ub.Places.GetPostsAsync(w.ProjectId, "issues")).Single().Replies);

        var deeper = await ua.Talk.ReplyAsync(new NewReply(reply.Value.Id, "Reported to the committee"));
        Assert.Equal(WriteStatus.Invalid, deeper.Status);
        Assert.Equal(WriteStatus.Invalid, (await ua.Talk.ReplyAsync(new NewReply(root.Id, " "))).Status);

        using var outsider = As(await NewUserAsync());
        Assert.Equal(WriteStatus.NotMember, (await outsider.Talk.ReplyAsync(new NewReply(root.Id, "hi"))).Status);
        Assert.Equal(WriteStatus.NotFound, (await ua.Talk.ReplyAsync(new NewReply(987654321, "hi"))).Status);
    }

    [Fact]
    public async Task A_member_has_one_review_per_page_and_saving_again_edits_it()
    {
        var w = await NewWorldAsync();
        var user = await MemberAsync(w.ProjectId);
        using var a = As(user);

        var first = await a.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 4, "Good location"));
        Assert.True(first.Ok, first.Error);
        Assert.Equal(4, first.Value!.Rating);
        Assert.False(first.Value.Edited);

        var second = await a.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 2, "Maintenance went downhill"));
        Assert.True(second.Ok, second.Error);
        Assert.Equal(first.Value.Id, second.Value!.Id);
        Assert.Equal(2, second.Value.Rating);
        Assert.True(second.Value.Edited);
        Assert.Equal("Maintenance went downhill", second.Value.Body);

        Assert.Equal(1, await a.Db.Posts.CountAsync(p => p.PlaceId == w.ProjectId && p.UserId == user.Id && p.Kind == PostKind.Review));
        var detail = (await a.Places.FindAsync(w.Slug)).Place!;
        Assert.Equal(1, detail.ReviewCount);
        Assert.Equal(2.0, detail.Rating);

        Assert.Equal(WriteStatus.Invalid, (await a.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 6, "x"))).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 0, "x"))).Status);
        using var outsider = As(await NewUserAsync());
        Assert.Equal(WriteStatus.NotMember, (await outsider.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 5, "x"))).Status);

        // The plain edit refuses a review (the rating lives in the review form); deleting it allows a new one.
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.EditAsync(first.Value.Id, "x")).Status);
        Assert.True((await a.Talk.DeleteAsync(first.Value.Id)).Ok);
        var again = await a.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 5, "Back to good"));
        Assert.True(again.Ok);
        Assert.NotEqual(first.Value.Id, again.Value!.Id);
    }

    [Fact]
    public async Task Only_the_author_edits_or_deletes_a_message_and_deleting_hides_it()
    {
        var w = await NewWorldAsync();
        var author = await MemberAsync(w.ProjectId);
        var other = await MemberAsync(w.ProjectId);
        using var a = As(author);
        using var o = As(other);
        var msg = (await a.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "first draft"))).Value!;

        Assert.Equal(WriteStatus.Forbidden, (await o.Talk.EditAsync(msg.Id, "hijack")).Status);
        Assert.Equal(WriteStatus.Forbidden, (await o.Talk.DeleteAsync(msg.Id)).Status);
        Assert.True((await a.Talk.EditAsync(msg.Id, "  second draft ")).Ok);
        var shown = (await a.Places.GetMessageAsync(w.ProjectId, msg.Id))!;
        Assert.Equal("second draft", shown.Body);
        Assert.True(shown.Edited);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.EditAsync(msg.Id, "")).Status);

        var reply = await o.Talk.ReplyAsync(new NewReply(msg.Id, "answering the draft"));
        Assert.True(reply.Ok, reply.Error);
        Assert.True((await a.Talk.DeleteAsync(msg.Id)).Ok);
        Assert.Null(await a.Places.GetMessageAsync(w.ProjectId, msg.Id));
        // After a reload it is still there as "Message deleted" (as in an open chat), without its text or actions.
        using var anon = As(null);
        foreach (var viewer in new[] { a, o, anon })
        {
            var chat = await viewer.Places.GetChatAsync(w.ProjectId, "house-hunters");
            var placeholder = chat.Single(m => m.Id == msg.Id);
            Assert.True(placeholder.Deleted);
            Assert.Equal("", placeholder.Body);
            Assert.Equal(viewer == a, placeholder.Mine); // stays on the author's side of the chat
            Assert.Empty(placeholder.Photos!);
            Assert.Equal("Deleted message", chat.Single(m => m.Id == reply.Value!.Id).Quote!.Body);
        }
        Assert.NotNull(await a.Db.Posts.SingleAsync(p => p.Id == msg.Id)); // soft delete
        Assert.Equal(WriteStatus.NotFound, (await a.Talk.EditAsync(msg.Id, "back")).Status);
    }

    [Fact]
    public async Task Reactions_toggle_and_join_is_for_group_deals()
    {
        var w = await NewWorldAsync();
        var a = await MemberAsync(w.ProjectId);
        var b = await MemberAsync(w.ProjectId);
        using var ua = As(a);
        using var ub = As(b);
        var chat = (await ua.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "Parking is chaos"))).Value!;
        var deal = (await ua.Talk.PostAsync(new NewPost(w.ProjectId, "deals", PostKind.Deal, "Solar heaters, need 10 flats"))).Value!;

        var on = await ub.Talk.ToggleReactionAsync(chat.Id, ReactionType.Helpful);
        Assert.Equal(new ReactionState(ReactionType.Helpful, true, 1), on.Value);
        Assert.Equal(1, (await ub.Places.GetMessageAsync(w.ProjectId, chat.Id))!.Helpful);
        Assert.Contains(ReactionType.Helpful, (await ub.Places.GetMessageAsync(w.ProjectId, chat.Id))!.MyReactions!);
        Assert.Empty((await ua.Places.GetMessageAsync(w.ProjectId, chat.Id))!.MyReactions!);
        Assert.Equal(new ReactionState(ReactionType.Helpful, true, 2), (await ua.Talk.ToggleReactionAsync(chat.Id, ReactionType.Helpful)).Value);
        Assert.Equal(new ReactionState(ReactionType.Helpful, false, 1), (await ub.Talk.ToggleReactionAsync(chat.Id, ReactionType.Helpful)).Value);

        Assert.Equal(WriteStatus.Invalid, (await ub.Talk.ToggleReactionAsync(chat.Id, ReactionType.Join)).Status);
        Assert.Equal(new ReactionState(ReactionType.Join, true, 1), (await ub.Talk.ToggleReactionAsync(deal.Id, ReactionType.Join)).Value);
        Assert.Equal(1, (await ua.Places.GetMessageAsync(w.ProjectId, deal.Id))!.Joined);
        Assert.Equal(new ReactionState(ReactionType.Join, false, 0), (await ub.Talk.ToggleReactionAsync(deal.Id, ReactionType.Join)).Value);

        using var outsider = As(await NewUserAsync());
        Assert.Equal(WriteStatus.NotMember, (await outsider.Talk.ToggleReactionAsync(chat.Id, ReactionType.Helpful)).Status);
        Assert.Equal(WriteStatus.NotFound, (await ub.Talk.ToggleReactionAsync(987654321, ReactionType.Helpful)).Status);
    }

    /// <summary>The poll form sends a closing time in India (+05:30); Npgsql only takes UTC for timestamptz, so the service converts it.</summary>
    [Fact]
    public async Task A_poll_closing_time_in_local_time_is_stored_as_utc()
    {
        var w = await NewWorldAsync();
        using var a = As(await MemberAsync(w.ProjectId));
        var closes = DateTimeOffset.UtcNow.AddDays(3).ToOffset(TimeSpan.FromMinutes(330));
        var created = await a.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "house-hunters", "Which weekend?", ["Sat", "Sun"], ClosesAt: closes));
        Assert.True(created.Ok, created.Error);
        var stored = await a.Db.Polls.AsNoTracking().Where(p => p.PostId == created.Value!.Id).Select(p => p.ClosesAt).SingleAsync();
        Assert.Equal(closes.UtcTicks / TimeSpan.TicksPerSecond, stored!.Value.UtcTicks / TimeSpan.TicksPerSecond);
    }

    [Fact]
    public async Task Any_member_starts_a_poll_and_only_members_vote()
    {
        var w = await NewWorldAsync();
        var author = await MemberAsync(w.ProjectId);
        var voter = await MemberAsync(w.ProjectId, MembershipRole.Tenant);
        using var a = As(author);
        using var v = As(voter);
        using var outsider = As(await NewUserAsync());

        Assert.Equal(WriteStatus.NotMember, (await outsider.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "house-hunters", "Q?", ["A", "B"]))).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "house-hunters", "Q?", ["A"]))).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "house-hunters", "Q?", ["A", "a"]))).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "house-hunters", " ", ["A", "B"]))).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "reviews", "Q?", ["A", "B"]))).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "house-hunters", "Q?", ["A", "B"], ClosesAt: DateTimeOffset.UtcNow.AddMinutes(-5)))).Status);

        var created = await a.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "house-hunters", "Which weekend for the clean-up drive?", ["Sat", "Sun"], ShowResultsBeforeVote: false));
        Assert.True(created.Ok, created.Error);
        var poll = created.Value!.Poll!;
        Assert.Equal(PostKind.Poll, created.Value.Kind);
        Assert.Equal(["Sat", "Sun"], poll.Options.Select(o => o.Text));
        Assert.All(poll.Options, o => Assert.Null(o.Votes));

        var sun = poll.Options[1].Id;
        Assert.Equal(WriteStatus.NotMember, (await outsider.Talk.VoteAsync(created.Value.Id, [sun])).Status);
        Assert.Equal(WriteStatus.Invalid, (await v.Talk.VoteAsync(created.Value.Id, [sun, poll.Options[0].Id])).Status);
        Assert.Equal(WriteStatus.NotFound, (await v.Talk.VoteAsync(987654321, [sun])).Status);
        Assert.True((await v.Talk.VoteAsync(created.Value.Id, [sun])).Ok);

        var after = (await v.Places.GetMessageAsync(w.ProjectId, created.Value.Id))!.Poll!;
        Assert.Equal([sun], after.MyVotes);
        Assert.Equal([0, 1], after.Options.Select(o => o.Votes)); // voting reveals the tallies to the voter
        Assert.All((await a.Places.GetMessageAsync(w.ProjectId, created.Value.Id))!.Poll!.Options, o => Assert.Null(o.Votes));

        // A poll is only made with its options, and its question doesn't change after people vote.
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Poll, "Bare poll?"))).Status);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.EditAsync(created.Value.Id, "Which weekday instead?")).Status);
    }

    [Fact]
    public async Task Photos_on_a_message_are_limited_to_four_and_must_be_jpeg_or_png()
    {
        var w = await NewWorldAsync();
        var user = await MemberAsync(w.ProjectId);
        using var a = As(user);

        var five = Enumerable.Range(0, 5).Select(_ => Photo()).ToList();
        var tooMany = await a.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Comment, "Slab done", five));
        Assert.Equal(WriteStatus.Invalid, tooMany.Status);
        Assert.False(await a.Db.Posts.AnyAsync(p => p.PlaceId == w.ProjectId && p.Body == "Slab done"));

        var bad = await a.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Comment, "With a gif", [Photo(), new PhotoUpload(new MemoryStream("GIF89a"u8.ToArray()))]));
        Assert.Equal(WriteStatus.Invalid, bad.Status);
        Assert.False(await a.Db.Posts.AnyAsync(p => p.PlaceId == w.ProjectId && p.Body == "With a gif"));
        Assert.Empty(Directory.GetFiles(_mediaDir)); // nothing left behind by the refused posts

        var four = FourPhotoMarkers.Select(m => Photo("GPSLATITUDE=" + m)).ToList();
        var ok = await a.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Comment, "Slab done", four));
        Assert.True(ok.Ok, ok.Error);
        Assert.Equal(4, ok.Value!.Photos!.Count);
        Assert.All(ok.Value.Photos, p => Assert.StartsWith("/media/", p.Url, StringComparison.Ordinal));
        foreach (var p in ok.Value.Photos)
        {
            var file = Media.PathFor(p.Url["/media/".Length..]);
            Assert.NotNull(file);
            Assert.DoesNotContain("GPSLATITUDE", Encoding.ASCII.GetString(await File.ReadAllBytesAsync(file)), StringComparison.Ordinal);
        }

        // Replies and reviews take photos too, and a review edit counts what it already has.
        var reply = await a.Talk.ReplyAsync(new NewReply(ok.Value.Id, "More", [Photo()]));
        Assert.True(reply.Ok);
        Assert.Single(reply.Value!.Photos!);
        Assert.True((await a.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 5, "Great", [Photo(), Photo(), Photo()]))).Ok);
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 5, "Great", [Photo(), Photo()]))).Status);
    }

    // ---------- live updates ----------

    [Fact]
    public async Task Events_reach_only_the_subscribers_of_that_page_and_stop_after_dispose()
    {
        var w = await NewWorldAsync();
        var user = await MemberAsync(w.ProjectId);
        var seen = new List<PlaceEvent>();
        var elsewhere = new List<PlaceEvent>();
        var sawRowAtDelivery = false;
        using var mine = _bus.Subscribe(w.ProjectId, e =>
        {
            lock (seen) seen.Add(e);
            using var check = fx.NewDb(); // runs after commit: the new row can already be read
            if (e.Kind == PlaceEventKind.PostAdded) sawRowAtDelivery = check.Posts.Any(p => p.Id == e.PostId);
        });
        using var other = _bus.Subscribe(w.OtherProjectId, e => elsewhere.Add(e));
        using var thrower = _bus.Subscribe(w.ProjectId, _ => throw new InvalidOperationException("a broken circuit"));

        using var a = As(user);
        var msg = (await a.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "hello"))).Value!;
        await a.Talk.ToggleReactionAsync(msg.Id, ReactionType.Helpful);
        await a.Talk.EditAsync(msg.Id, "hello again");
        var poll = (await a.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "house-hunters", "Q?", ["A", "B"]))).Value!;
        await a.Talk.VoteAsync(poll.Id, [poll.Poll!.Options[0].Id]);
        await a.Talk.DeleteAsync(msg.Id);

        Assert.Equal(
            [PlaceEventKind.PostAdded, PlaceEventKind.ReactionChanged, PlaceEventKind.PostEdited, PlaceEventKind.PostAdded, PlaceEventKind.PollVoted, PlaceEventKind.PostDeleted],
            seen.Select(e => e.Kind));
        Assert.All(seen, e => Assert.Equal(w.ProjectId, e.PlaceId));
        Assert.Equal(msg.Id, seen[0].PostId);
        Assert.True(sawRowAtDelivery);
        Assert.Empty(elsewhere);

        mine.Dispose();
        var before = seen.Count;
        await a.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "after unsubscribe"));
        Assert.Equal(before, seen.Count);
    }

    [Fact]
    public async Task The_bus_is_safe_under_concurrent_subscribing_and_publishing()
    {
        var bus = new PlaceEventBus();
        var delivered = 0;
        using var keep = bus.Subscribe(1, _ => Interlocked.Increment(ref delivered));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            for (var n = 0; n < 500; n++)
            {
                using var sub = bus.Subscribe(1, _ => { });
                bus.Publish(new PlaceEvent(PlaceEventKind.PostAdded, 1, n));
                bus.Publish(new PlaceEvent(PlaceEventKind.PostAdded, 2 + i, n));
            }
        })));
        Assert.Equal(8 * 500, delivered);
    }

    // ---------- privacy of every new model ----------

    [Fact]
    public async Task No_model_leaks_a_flat_number_and_public_models_never_carry_notes_or_private_photos()
    {
        var w = await NewWorldAsync();
        var (owner, homeId, slug) = await OwnerWithPrivateHomeAsync(w, "1403");
        using var o = As(owner);
        Assert.True((await o.Home.PublishAsync(homeId)).Ok);
        Assert.True((await o.Home.SetFactsAsync(homeId, new HomeFacts(null, "980 sq ft", "North", null))).Ok);
        Assert.True((await o.Home.AddNoteAsync(homeId, "SECRETNOTE-pan-and-loan-details")).Ok);
        var photo = (await o.Home.AddPhotoAsync(homeId, Photo())).Value!;
        var posted = await o.Talk.PostAsync(new NewPost(homeId, null, PostKind.Comment, "A normal public message"));
        var reply = await o.Talk.ReplyAsync(new NewReply(posted.Value!.Id, "and a reply"));
        var stranger = await MemberAsync(w.ProjectId);
        var claimant = await NewUserAsync();
        using var cl = As(claimant);
        var claimJoin = await cl.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, await UnitAsync(w.ProjectId, "1403"));
        Assert.True(claimJoin.Value!.ClaimPending);

        var outputs = new List<object>();
        foreach (var viewer in new User?[] { null, stranger, claimant, owner })
        {
            using var s = As(viewer);
            outputs.Add(await s.Places.FindAsync(slug));
            outputs.Add(await s.Places.FindAsync(w.Slug));
            outputs.Add(await s.Places.GetChatAsync(homeId, "main"));
            outputs.Add(await s.Places.GetPostsAsync(homeId));
            outputs.Add(await s.Places.GetPeopleAsync(homeId));
            outputs.Add(await s.Places.GetUnitsAsync(w.ProjectId));
            outputs.Add((object?)await s.Places.GetMessageAsync(homeId, reply.Value!.Id) ?? "none");
            outputs.Add(await s.Members.GetAccessAsync(homeId));
            outputs.Add(await s.Feed.GetFeedAsync(new FeedQuery(Kind: FeedKind.Homes)));
            outputs.Add(await s.Feed.GetFeedAsync(new FeedQuery()));
            outputs.Add(await s.Profile.GetMyPagesAsync());
            outputs.Add(await s.Profile.GetMyPendingClaimsAsync());
            outputs.Add(await s.Home.GetClaimRequestsAsync());
            outputs.Add((object?)await s.Profile.GetAsync() ?? "none");
        }
        outputs.Add(posted);
        outputs.Add(claimJoin);
        outputs.Add(reply);

        var json = Timestamp().Replace(JsonSerializer.Serialize(outputs), "\"<time>\"");
        Assert.DoesNotContain("1403", json, StringComparison.Ordinal);
        Assert.DoesNotContain("UnitNo", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SECRETNOTE", json, StringComparison.Ordinal);
        Assert.DoesNotContain("private-media", json, StringComparison.Ordinal);
        Assert.DoesNotContain(photo.Url, json, StringComparison.Ordinal);

        // The claimant's own record has the notes and photos, but still no flat number.
        var record = await o.Home.GetAsync(homeId);
        var recordJson = Timestamp().Replace(JsonSerializer.Serialize(record), "\"<time>\"");
        Assert.Contains("SECRETNOTE", recordJson, StringComparison.Ordinal);
        Assert.Contains(photo.Url, recordJson, StringComparison.Ordinal);
        Assert.DoesNotContain("1403", recordJson, StringComparison.Ordinal);
        Assert.DoesNotContain("UnitNo", recordJson, StringComparison.OrdinalIgnoreCase);

        // Joining reports the page's slug, never the number; the picker is the one place numbers are returned.
        var joinJson = JsonSerializer.Serialize((await o.Members.GetUnitChoicesAsync(w.ProjectId)).Count);
        Assert.NotEmpty(joinJson);
        var joiner = await NewUserAsync();
        using var j = As(joiner);
        var joined = await j.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, await UnitAsync(w.ProjectId, "1404"));
        Assert.True(joined.Value!.ClaimedUnit);
        Assert.DoesNotContain("1404", JsonSerializer.Serialize(joined), StringComparison.Ordinal);
    }

    [GeneratedRegex("\"\\d{4}-\\d{2}-\\d{2}T[^\"]*\"")]
    private static partial Regex Timestamp();
}
