using System.Text.Json;
using System.Text.RegularExpressions;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using HouseChat.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data.Tests;

// Petitions on a project's Board (section 3.5).
public sealed partial class WriteTests
{
    private static readonly MembershipRole[] AllSigners = [MembershipRole.Buyer, MembershipRole.Tenant, MembershipRole.Prospect];

    private static NewPetition Draft(long projectId, IReadOnlyList<MembershipRole>? roles = null, DateTimeOffset? closes = null, string topic = "progress") =>
        new(projectId, topic, "Fix the lifts before handover", "Lifts in Tower C must be installed and tested before possession.", "The builder", closes, roles ?? AllSigners);

    private static SignPetition Sign(string name = "Anita Rao", bool includeFlat = false) => new(name, true, includeFlat);

    private static async Task<PetitionDetail> StartAsync(Actor organiser, long projectId, IReadOnlyList<MembershipRole>? roles = null, DateTimeOffset? closes = null)
    {
        var made = await organiser.Petitions.CreateAsync(Draft(projectId, roles, closes));
        Assert.True(made.Ok, made.Error);
        return made.Value!;
    }

    private static string StripTimes(string json) => Regex.Replace(json, "\"\\d{4}-\\d{2}-\\d{2}T[^\"]*\"", "\"<time>\"");

    [Fact]
    public async Task A_buyer_starts_a_petition_and_its_card_lands_in_the_topic()
    {
        var w = await NewWorldAsync();
        var (buyer, a) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _ = a;
        var options = await a.Petitions.GetStartOptionsAsync(w.ProjectId);
        Assert.True(options.CanStart);
        Assert.Equal(AllSigners, options.SignRoles);
        Assert.True((await a.Members.GetAccessAsync(w.ProjectId)).CanStartPetition);

        // The sheet sends the end of a day in India (+05:30); the database only takes UTC, so the service converts it.
        var closes = DateTimeOffset.UtcNow.AddDays(10).ToOffset(TimeSpan.FromMinutes(330));
        var made = await StartAsync(a, w.ProjectId, [MembershipRole.Buyer, MembershipRole.Tenant], closes);
        Assert.Equal(closes.UtcTicks / TimeSpan.TicksPerSecond, made.ClosesAt!.Value.UtcTicks / TimeSpan.TicksPerSecond);
        Assert.Equal(PetitionStatus.Open, made.Status);
        Assert.Equal("The builder", made.AddressedTo);
        Assert.Equal([MembershipRole.Buyer, MembershipRole.Tenant], made.AllowedRoles);
        Assert.True(made.IsOrganiser && made.CanManage);
        Assert.Equal(0, made.Counts.Total);
        Assert.Equal("progress", made.Discussion.ThreadKey);
        Assert.Equal("Construction and handover", made.Discussion.ThreadTitle);

        // The card is a message of kind Petition in that topic, carrying the live counts, and replies quote it.
        var chat = await a.Places.GetChatAsync(w.ProjectId, "progress");
        var card = Assert.Single(chat, m => m.Kind == PostKind.Petition);
        Assert.Equal(made.Discussion.PostId, card.Id);
        Assert.Equal(made.Id, card.Petition!.PetitionId);
        Assert.Equal(0, card.Petition.Signed);
        Assert.Equal([MembershipRole.Buyer, MembershipRole.Tenant], card.Petition.AllowedRoles);
        Assert.False(card.Petition.SignedByMe);
        Assert.Equal("progress", card.ThreadKey);
        Assert.True((await a.Talk.ReplyAsync(new NewReply(card.Id, "Please sign if you agree"))).Ok);
        Assert.Equal(1, (await a.Petitions.GetAsync(made.Id))!.Discussion.Replies);

        var board = await a.Petitions.GetBoardAsync(w.ProjectId);
        var listed = Assert.Single(board.Open);
        Assert.Equal(made.Id, listed.Id);
        Assert.Empty(board.Closed);
        Assert.Equal(buyer.Id, (await a.Db.Petitions.AsNoTracking().SingleAsync(p => p.Id == made.Id)).OrganiserId);
    }

    [Fact]
    public async Task Only_allowed_members_start_and_the_input_is_checked()
    {
        var w = await NewWorldAsync();
        var (_, buyer) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _b = buyer;
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        using var outsider = As(await NewUserAsync());
        using var nobody = As(null);

        Assert.Equal(WriteStatus.Forbidden, (await tenant.Petitions.CreateAsync(Draft(w.ProjectId))).Status);
        Assert.False((await tenant.Petitions.GetStartOptionsAsync(w.ProjectId)).CanStart);
        Assert.Equal(WriteStatus.NotMember, (await outsider.Petitions.CreateAsync(Draft(w.ProjectId))).Status);
        Assert.Equal(WriteStatus.NotSignedIn, (await nobody.Petitions.CreateAsync(Draft(w.ProjectId))).Status);
        Assert.Equal(WriteStatus.NotFound, (await buyer.Petitions.CreateAsync(Draft(987654321))).Status);

        NewPetition With(Func<NewPetition, NewPetition> change) => change(Draft(w.ProjectId));
        var bad = new[]
        {
            With(p => p with { Title = " " }),
            With(p => p with { Title = new string('t', 121) }),
            With(p => p with { Body = "" }),
            With(p => p with { Body = new string('b', 4001) }),
            With(p => p with { AddressedTo = "" }),
            With(p => p with { AddressedTo = new string('a', 121) }),
            With(p => p with { ClosesAt = DateTimeOffset.UtcNow.AddMinutes(-1) }),
            With(p => p with { AllowedRoles = [] }),
            With(p => p with { AllowedRoles = [MembershipRole.BuilderRep] }),
            With(p => p with { AllowedRoles = [MembershipRole.Buyer, MembershipRole.Broker] }),
            With(p => p with { AllowedRoles = [MembershipRole.Finance] }),
            With(p => p with { ThreadKey = "reviews" }),
            With(p => p with { ThreadKey = "general" }),
            With(p => p with { ThreadKey = "residents" }), // not open yet
        };
        foreach (var petition in bad)
        {
            var result = await buyer.Petitions.CreateAsync(petition);
            Assert.True(result.Status is WriteStatus.Invalid or WriteStatus.Forbidden, $"{petition.Title}/{petition.ThreadKey}: {result.Status}");
        }
        Assert.Empty((await buyer.Petitions.GetBoardAsync(w.ProjectId)).Open);

        // The limits themselves are fine.
        Assert.True((await buyer.Petitions.CreateAsync(Draft(w.ProjectId) with { Title = new string('t', 120), Body = new string('b', 4000), AddressedTo = new string('a', 120) })).Ok);
    }

    [Fact]
    public async Task Signing_follows_the_petitions_open_to_list_and_needs_a_real_name_and_the_tick()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var petition = await StartAsync(organiser, w.ProjectId, [MembershipRole.Buyer, MembershipRole.Tenant]);

        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        var (_, prospect) = await ActorAsync(w.ProjectId, MembershipRole.Prospect);
        using var _p = prospect;
        var (_, builder) = await ActorAsync(w.ProjectId, MembershipRole.BuilderRep);
        using var _bd = builder;
        var (_, broker) = await ActorAsync(w.ProjectId, MembershipRole.Broker);
        using var _bk = broker;
        using var outsider = As(await NewUserAsync());
        using var nobody = As(null);

        // Not on the list, so no: the prospect sees why.
        Assert.Equal(WriteStatus.Forbidden, (await prospect.Petitions.SignAsync(petition.Id, Sign())).Status);
        var seen = (await prospect.Petitions.GetAsync(petition.Id))!;
        Assert.False(seen.CanSign);
        Assert.Contains("owners of flats", seen.WhyNot, StringComparison.Ordinal);
        Assert.Equal(WriteStatus.NotMember, (await outsider.Petitions.SignAsync(petition.Id, Sign())).Status);
        Assert.Equal(WriteStatus.NotSignedIn, (await nobody.Petitions.SignAsync(petition.Id, Sign())).Status);
        Assert.Equal(WriteStatus.NotFound, (await tenant.Petitions.SignAsync(987654321, Sign())).Status);

        // A name and the tick are needed.
        Assert.Equal(WriteStatus.Invalid, (await tenant.Petitions.SignAsync(petition.Id, new SignPetition("Meera Joshi", false))).Status);
        foreach (var name in new[] { "", " ", "M", new string('n', 81), "Meera\nJoshi" })
            Assert.Equal(WriteStatus.Invalid, (await tenant.Petitions.SignAsync(petition.Id, Sign(name))).Status);
        Assert.Equal(0, (await organiser.Petitions.GetAsync(petition.Id))!.Counts.Total);

        var signed = await tenant.Petitions.SignAsync(petition.Id, Sign("  Meera Joshi  "));
        Assert.True(signed.Ok, signed.Error);
        Assert.Equal(1, signed.Value!.Counts.Total);
        Assert.Equal("Meera Joshi", signed.Value.MySignature!.Name);
        Assert.Equal(WriteStatus.Conflict, (await tenant.Petitions.SignAsync(petition.Id, Sign())).Status);

        // Builder reps and brokers never sign, even when the petition's list was tampered with.
        await organiser.Db.Petitions.Where(p => p.Id == petition.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.AllowedRoles, [.. AllSigners, MembershipRole.BuilderRep, MembershipRole.Broker, MembershipRole.Finance]));
        Assert.Equal(WriteStatus.Forbidden, (await builder.Petitions.SignAsync(petition.Id, Sign("Sample Developers"))).Status);
        Assert.Equal(WriteStatus.Forbidden, (await broker.Petitions.SignAsync(petition.Id, Sign("A Broker"))).Status);
        Assert.False((await builder.Petitions.GetAsync(petition.Id))!.CanSign);
        Assert.Equal(1, (await organiser.Petitions.GetAsync(petition.Id))!.Counts.Total);
    }

    [Fact]
    public async Task A_signer_can_withdraw_while_open_and_sign_again()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var petition = await StartAsync(organiser, w.ProjectId);
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;

        Assert.Equal(WriteStatus.NotFound, (await tenant.Petitions.WithdrawAsync(petition.Id)).Status); // hasn't signed
        Assert.True((await tenant.Petitions.SignAsync(petition.Id, Sign("Meera Joshi"))).Ok);
        Assert.True((await organiser.Petitions.SignAsync(petition.Id, Sign("Anita Rao"))).Ok);

        var withdrawn = await tenant.Petitions.WithdrawAsync(petition.Id);
        Assert.True(withdrawn.Ok, withdrawn.Error);
        Assert.Equal(1, withdrawn.Value!.Counts.Total);
        Assert.Null(withdrawn.Value.MySignature);
        Assert.True(withdrawn.Value.CanSign);
        Assert.DoesNotContain((await organiser.Petitions.GetAsync(petition.Id))!.Signers!, s => s.Name == "Meera Joshi");
        Assert.Equal(WriteStatus.NotFound, (await tenant.Petitions.WithdrawAsync(petition.Id)).Status);

        var again = await tenant.Petitions.SignAsync(petition.Id, Sign("Meera A. Joshi"));
        Assert.True(again.Ok, again.Error);
        Assert.Equal(2, again.Value!.Counts.Total);
        Assert.Equal(2, await organiser.Db.PetitionSignatures.CountAsync(s => s.PetitionId == petition.Id)); // the same row came back

        // Once closed, signatures are final.
        Assert.True((await organiser.Petitions.CloseAsync(petition.Id, "Sent to the builder")).Ok);
        Assert.Equal(WriteStatus.Conflict, (await tenant.Petitions.WithdrawAsync(petition.Id)).Status);
        Assert.Equal(2, (await tenant.Petitions.GetAsync(petition.Id))!.Counts.Total);
    }

    [Fact]
    public async Task Counts_by_role_and_flats_covered_count_co_owners_once()
    {
        var w = await NewWorldAsync();
        var (owner1, home1, _) = await OwnerWithPrivateHomeAsync(w, "1203");
        var coOwner = await CoOwnerAsync(w, owner1, "1203");
        var (owner2, _, _) = await OwnerWithPrivateHomeAsync(w, "1204");
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        // Waiting for an owner to accept, so no flat of theirs yet.
        var pending = await NewUserAsync();
        using (var p = As(pending))
            Assert.True((await p.Members.JoinAsync(w.ProjectId, MembershipRole.Buyer, await UnitAsync(w.ProjectId, "1203"))).Value!.ClaimPending);

        var petition = await StartAsync(organiser, w.ProjectId);
        foreach (var (user, name) in new[] { (owner1, "Owner One"), (coOwner, "Co Owner"), (owner2, "Owner Two"), (pending, "Pending Claimant") })
        {
            using var a = As(user);
            Assert.True((await a.Petitions.SignAsync(petition.Id, Sign(name))).Ok);
        }
        Assert.True((await tenant.Petitions.SignAsync(petition.Id, Sign("Meera Joshi"))).Ok);
        Assert.True((await organiser.Petitions.SignAsync(petition.Id, Sign("No Flat Buyer"))).Ok); // a buyer who gave no flat

        var counts = (await tenant.Petitions.GetAsync(petition.Id))!.Counts;
        Assert.Equal(6, counts.Total);
        Assert.Equal(5, counts.ByRole.Single(r => r.Role == MembershipRole.Buyer).Count);
        Assert.Equal(1, counts.ByRole.Single(r => r.Role == MembershipRole.Tenant).Count);
        Assert.Equal(2, counts.FlatsCovered); // 1203 (two co-owners) and 1204; the pending claim and the flat-less buyer add none

        // The card in the chat carries the same total, and the board too.
        Assert.Equal(6, (await tenant.Places.GetChatAsync(w.ProjectId, "progress")).Single(m => m.Kind == PostKind.Petition).Petition!.Signed);
        Assert.Equal(6, (await tenant.Petitions.GetBoardAsync(w.ProjectId)).Open.Single().Signed);
        Assert.NotEqual(0, home1);
    }

    [Fact]
    public async Task Members_see_signers_with_tower_and_floor_band_and_everyone_else_sees_counts_only()
    {
        var w = await NewWorldAsync();
        var (owner, _, _) = await OwnerWithPrivateHomeAsync(w, "1203");
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        var petition = await StartAsync(organiser, w.ProjectId);
        using (var a = As(owner)) Assert.True((await a.Petitions.SignAsync(petition.Id, Sign("Priya Nair", includeFlat: true))).Ok);
        Assert.True((await tenant.Petitions.SignAsync(petition.Id, Sign("Meera Joshi"))).Ok);

        var asMember = (await organiser.Petitions.GetAsync(petition.Id))!;
        Assert.True(asMember.IsMember);
        var priya = asMember.Signers!.Single(s => s.Name == "Priya Nair");
        Assert.Equal(("C", "floor 12", MembershipRole.Buyer), (priya.Tower, priya.FloorBand, priya.Role));
        var meera = asMember.Signers!.Single(s => s.Name == "Meera Joshi");
        Assert.Null(meera.Tower);
        Assert.Null(meera.FloorBand);

        // Signed out, and signed in but not a member: counts only, no names.
        using var nobody = As(null);
        using var outsider = As(await NewUserAsync());
        foreach (var viewer in new[] { nobody, outsider })
        {
            var seen = (await viewer.Petitions.GetAsync(petition.Id))!;
            Assert.Null(seen.Signers);
            Assert.False(seen.IsMember);
            Assert.False(seen.CanSign);
            Assert.Equal(2, seen.Counts.Total);
            Assert.DoesNotContain("Priya", JsonSerializer.Serialize(new object[] { seen, await viewer.Petitions.GetBoardAsync(w.ProjectId) }), StringComparison.Ordinal);
            Assert.Equal(2, (await viewer.Petitions.GetBoardAsync(w.ProjectId)).Open.Single().Signed);
        }
    }

    [Fact]
    public async Task No_flat_number_appears_in_any_petition_read_model()
    {
        var w = await NewWorldAsync();
        var (owner, _, _) = await OwnerWithPrivateHomeAsync(w, "1203");
        var coOwner = await CoOwnerAsync(w, owner, "1203");
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var petition = await StartAsync(organiser, w.ProjectId);
        foreach (var user in new[] { owner, coOwner })
        {
            using var a = As(user);
            Assert.True((await a.Petitions.SignAsync(petition.Id, Sign("Some Owner", includeFlat: true))).Ok); // even when they allow it for the export
        }
        Assert.True((await organiser.Petitions.PostUpdateAsync(petition.Id, "Sent to the builder")).Ok);

        using var nobody = As(null);
        using var outsider = As(await NewUserAsync());
        using var ownerActor = As(owner);
        var outputs = new List<object>();
        foreach (var viewer in new[] { organiser, ownerActor, outsider, nobody })
        {
            outputs.Add(await viewer.Petitions.GetBoardAsync(w.ProjectId));
            outputs.Add((object?)await viewer.Petitions.GetAsync(petition.Id) ?? "none");
            outputs.Add(await viewer.Petitions.GetStartOptionsAsync(w.ProjectId));
            outputs.Add(await viewer.Places.GetChatAsync(w.ProjectId, "progress"));
            outputs.Add(await viewer.Places.GetPostsAsync(w.ProjectId));
            outputs.Add((await viewer.Places.FindAsync(w.Slug)).Place!);
        }
        var json = StripTimes(JsonSerializer.Serialize(outputs));
        Assert.DoesNotContain("\"1203\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("1203", Regex.Replace(json, "\"[A-Za-z]*Id\":\\d+", ""), StringComparison.Ordinal);
        Assert.DoesNotContain("UnitNo", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FlatNo", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Some Owner", json, StringComparison.Ordinal); // control: names are in there for members
    }

    [Fact]
    public async Task The_export_is_for_the_organiser_and_has_a_flat_number_only_when_the_signer_allowed_it()
    {
        var w = await NewWorldAsync();
        var (ownerA, _, _) = await OwnerWithPrivateHomeAsync(w, "1203");
        var (ownerB, _, _) = await OwnerWithPrivateHomeAsync(w, "1204");
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        var (_, prospect) = await ActorAsync(w.ProjectId, MembershipRole.Prospect);
        using var _p = prospect;
        var petition = await StartAsync(organiser, w.ProjectId);
        // The signing sheet offers "include my flat number" only to someone with an accepted flat claim here.
        Assert.False(petition.HasFlat);
        Assert.False((await tenant.Petitions.GetAsync(petition.Id))!.HasFlat);

        using (var a = As(ownerA))
        {
            Assert.True((await a.Petitions.GetAsync(petition.Id))!.HasFlat);
            Assert.True((await a.Petitions.SignAsync(petition.Id, Sign("Priya Nair", includeFlat: true))).Ok);
        }
        using (var b = As(ownerB)) Assert.True((await b.Petitions.SignAsync(petition.Id, Sign("Vikram, \"Vik\" Rao", includeFlat: false))).Ok);
        Assert.True((await tenant.Petitions.SignAsync(petition.Id, Sign("Meera Joshi", includeFlat: true))).Ok); // no flat: nothing to include
        Assert.True((await prospect.Petitions.SignAsync(petition.Id, Sign("=SUM(A1)"))).Ok);
        Assert.True((await prospect.Petitions.WithdrawAsync(petition.Id)).Ok); // withdrawn: not exported

        var export = await organiser.Petitions.ExportCsvAsync(petition.Id);
        Assert.NotNull(export);
        Assert.Equal($"petition-{petition.Id}-signatures.csv", export.FileName);
        var lines = export.Csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Name,Role,Tower,Floor band,Flat number", lines[0]);
        Assert.Equal(4, lines.Length); // header + three live signatures
        Assert.Contains("Priya Nair,Existing buyer,C,floor 12,1203", lines);
        Assert.Contains("\"Vikram, \"\"Vik\"\" Rao\",Existing buyer,C,floor 12,", lines); // quoted, and 1204 is absent
        Assert.Contains("Meera Joshi,Tenant / resident,,,", lines);
        Assert.DoesNotContain("1204", export.Csv, StringComparison.Ordinal);
        Assert.DoesNotContain("=SUM", export.Csv, StringComparison.Ordinal);

        // A name that starts like a formula is defused.
        Assert.Equal("'=SUM(A1)", PetitionService.Cell("=SUM(A1)"));
        Assert.Equal("\"a,b\"", PetitionService.Cell("a,b"));

        // Nobody else gets it: not another member, a signer, a moderator, an outsider or a signed-out visitor.
        using var moderator = As(await NewModeratorAsync());
        using var outsider = As(await NewUserAsync());
        using var nobody = As(null);
        using var signer = As(ownerA);
        foreach (var other in new[] { tenant, signer, moderator, outsider, nobody })
            Assert.Null(await other.Petitions.ExportCsvAsync(petition.Id));
        Assert.Null(await organiser.Petitions.ExportCsvAsync(987654321));
    }

    private async Task<User> NewModeratorAsync()
    {
        var user = await NewUserAsync("Moderator");
        await using var db = fx.NewDb();
        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsModerator, true));
        return user;
    }

    [Fact]
    public async Task Updates_and_closing_are_the_organisers_and_moderators_may_close_or_remove()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (_, member) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _m = member;
        using var moderator = As(await NewModeratorAsync());
        var petition = await StartAsync(organiser, w.ProjectId);
        var other = await StartAsync(member, w.ProjectId);

        // Updates: organiser only, short.
        Assert.Equal(WriteStatus.Forbidden, (await member.Petitions.PostUpdateAsync(petition.Id, "I think we should")).Status);
        Assert.Equal(WriteStatus.Forbidden, (await moderator.Petitions.PostUpdateAsync(petition.Id, "Moderator note")).Status);
        Assert.Equal(WriteStatus.Invalid, (await organiser.Petitions.PostUpdateAsync(petition.Id, " ")).Status);
        Assert.Equal(WriteStatus.Invalid, (await organiser.Petitions.PostUpdateAsync(petition.Id, new string('u', 501))).Status);
        var update = await organiser.Petitions.PostUpdateAsync(petition.Id, "Sent to the builder on 2 Dec");
        Assert.True(update.Ok, update.Error);
        Assert.Equal(["Sent to the builder on 2 Dec"], (await member.Petitions.GetAsync(petition.Id))!.Updates.Select(u => u.Body));

        // Closing: organiser only (plus moderators), with an outcome.
        Assert.Equal(WriteStatus.Forbidden, (await member.Petitions.CloseAsync(petition.Id, "Done")).Status);
        Assert.Equal(WriteStatus.Invalid, (await organiser.Petitions.CloseAsync(petition.Id, " ")).Status);
        Assert.Equal(WriteStatus.Invalid, (await organiser.Petitions.CloseAsync(petition.Id, new string('o', 201))).Status);
        Assert.True((await organiser.Petitions.CloseAsync(petition.Id, "Builder replied")).Ok);
        Assert.Equal(WriteStatus.Conflict, (await organiser.Petitions.CloseAsync(petition.Id, "Again")).Status);
        var closed = (await member.Petitions.GetAsync(petition.Id))!;
        Assert.Equal((PetitionStatus.Closed, "Builder replied"), (closed.Status, closed.Outcome));
        Assert.Equal(WriteStatus.Conflict, (await member.Petitions.SignAsync(petition.Id, Sign("A Member"))).Status);
        Assert.True((await organiser.Petitions.PostUpdateAsync(petition.Id, "Builder replied on 9 Dec")).Ok); // updates continue after closing

        var board = await member.Petitions.GetBoardAsync(w.ProjectId);
        Assert.Equal([other.Id], board.Open.Select(p => p.Id));
        var recent = Assert.Single(board.Closed);
        Assert.Equal((petition.Id, "Builder replied"), (recent.Id, recent.Outcome));
        Assert.Equal(PetitionStatus.Closed, (await member.Places.GetChatAsync(w.ProjectId, "progress")).Single(m => m.Petition?.PetitionId == petition.Id).Petition!.Status);

        // A moderator may close someone else's petition (no outcome needed) and remove one that breaks the rules.
        Assert.True((await moderator.Petitions.CloseAsync(other.Id, null)).Ok);
        Assert.Equal("Closed by a moderator", (await member.Petitions.GetAsync(other.Id))!.Outcome);
        Assert.Equal(WriteStatus.Forbidden, (await organiser.Petitions.RemoveAsync(petition.Id)).Status);
        Assert.Equal(WriteStatus.Forbidden, (await member.Petitions.RemoveAsync(petition.Id)).Status);
        Assert.True((await moderator.Petitions.RemoveAsync(petition.Id)).Ok);
        Assert.Null(await member.Petitions.GetAsync(petition.Id));
        Assert.DoesNotContain((await member.Petitions.GetBoardAsync(w.ProjectId)).Closed, p => p.Id == petition.Id);
        Assert.Null(await member.Places.GetMessageAsync(w.ProjectId, petition.Discussion.PostId));
        Assert.Null(await organiser.Petitions.ExportCsvAsync(petition.Id));
    }

    [Fact]
    public async Task A_petition_closes_itself_at_its_closing_date_and_the_board_orders_by_deadline()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        var noDate = await StartAsync(organiser, w.ProjectId);
        var later = await StartAsync(organiser, w.ProjectId, closes: DateTimeOffset.UtcNow.AddDays(30));
        var soon = await StartAsync(organiser, w.ProjectId, closes: DateTimeOffset.UtcNow.AddDays(2));
        var lapsing = await StartAsync(organiser, w.ProjectId, closes: DateTimeOffset.UtcNow.AddDays(1));

        Assert.Equal([lapsing.Id, soon.Id, later.Id, noDate.Id], (await tenant.Petitions.GetBoardAsync(w.ProjectId)).Open.Select(p => p.Id));

        // Time passes (the date is moved into the past, as waiting a day would).
        await organiser.Db.Petitions.Where(p => p.Id == lapsing.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.ClosesAt, DateTimeOffset.UtcNow.AddMinutes(-5)));
        Assert.Equal(PetitionStatus.Closed, (await tenant.Places.GetChatAsync(w.ProjectId, "progress")).Single(m => m.Petition?.PetitionId == lapsing.Id).Petition!.Status);
        Assert.Equal(WriteStatus.Conflict, (await tenant.Petitions.SignAsync(lapsing.Id, Sign("Meera Joshi"))).Status);
        var detail = (await tenant.Petitions.GetAsync(lapsing.Id))!;
        Assert.Equal(PetitionStatus.Closed, detail.Status);
        Assert.NotNull(detail.ClosedAt);
        var board = await tenant.Petitions.GetBoardAsync(w.ProjectId);
        Assert.Equal([soon.Id, later.Id, noDate.Id], board.Open.Select(p => p.Id));
        Assert.Equal([lapsing.Id], board.Closed.Select(p => p.Id));
    }

    [Fact]
    public async Task Petition_writes_publish_live_events()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        var seen = new List<PlaceEvent>();
        using var sub = _bus.Subscribe(w.ProjectId, seen.Add);

        var petition = await StartAsync(organiser, w.ProjectId);
        Assert.True((await tenant.Petitions.SignAsync(petition.Id, Sign("Meera Joshi"))).Ok);
        Assert.True((await tenant.Petitions.WithdrawAsync(petition.Id)).Ok);
        Assert.True((await organiser.Petitions.PostUpdateAsync(petition.Id, "Sent")).Ok);
        Assert.True((await organiser.Petitions.CloseAsync(petition.Id, "Done")).Ok);

        var card = petition.Discussion.PostId;
        Assert.Equal(
            [PlaceEventKind.PostAdded, PlaceEventKind.PetitionCreated, PlaceEventKind.PetitionSigned, PlaceEventKind.PetitionSigned, PlaceEventKind.PetitionUpdated, PlaceEventKind.PetitionClosed],
            seen.Select(e => e.Kind));
        Assert.All(seen, e => Assert.Equal((w.ProjectId, card), (e.PlaceId, e.PostId)));
    }

    [Fact]
    public async Task Policy_decides_who_starts_petitions_and_who_an_organiser_may_let_sign()
    {
        var w = await NewWorldAsync();
        var policy = fx.NewPolicy();
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant, policy);
        using var _t = tenant;
        var (_, buyer) = await ActorAsync(w.ProjectId, MembershipRole.Buyer, policy);
        using var _b = buyer;
        Assert.Equal(WriteStatus.Forbidden, (await tenant.Petitions.CreateAsync(Draft(w.ProjectId))).Status);

        // A project override lets tenants start petitions here, and takes prospects off the list of who may sign.
        await using (var db = fx.NewDb())
        {
            db.TopicPolicies.Add(new TopicPolicy { ProjectId = w.ProjectId, TopicKey = "petition.start", Role = MembershipRole.Tenant, Permission = TopicAccess.Post });
            db.TopicPolicies.Add(new TopicPolicy { ProjectId = w.ProjectId, TopicKey = "petition.sign", Role = MembershipRole.Prospect, Permission = TopicAccess.Read });
            await db.SaveChangesAsync();
        }
        policy.Invalidate();
        Assert.True((await tenant.Members.GetAccessAsync(w.ProjectId)).CanStartPetition);
        Assert.Equal([MembershipRole.Buyer, MembershipRole.Tenant], (await buyer.Petitions.GetStartOptionsAsync(w.ProjectId)).SignRoles);
        Assert.Equal(WriteStatus.Invalid, (await buyer.Petitions.CreateAsync(Draft(w.ProjectId))).Status); // includes prospects
        // The card is a post, so a tenant can't start one in Construction (read-only for tenants) or Owners, only where they post.
        Assert.Equal(WriteStatus.Forbidden, (await tenant.Petitions.CreateAsync(Draft(w.ProjectId, [MembershipRole.Buyer, MembershipRole.Tenant]))).Status);
        Assert.Equal(WriteStatus.Forbidden, (await tenant.Petitions.CreateAsync(Draft(w.ProjectId, [MembershipRole.Buyer, MembershipRole.Tenant], topic: "owners"))).Status);
        Assert.True((await tenant.Petitions.CreateAsync(Draft(w.ProjectId, [MembershipRole.Buyer, MembershipRole.Tenant], topic: "issues"))).Ok);
    }

    /// <summary>
    /// A close that is in flight while someone signs: the signature waits for it and is refused, instead of landing on a closed
    /// petition. The close is held open in another connection, as an organiser's or moderator's save would be.
    /// </summary>
    [Fact]
    public async Task A_signature_racing_a_close_waits_for_it_and_is_refused()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        var petition = await StartAsync(organiser, w.ProjectId);

        await using var closer = fx.NewDb();
        await using (var tx = await closer.Database.BeginTransactionAsync())
        {
            await closer.Petitions.Where(p => p.Id == petition.Id).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, PetitionStatus.Closed).SetProperty(p => p.Outcome, "Sent").SetProperty(p => p.ClosedAt, DateTimeOffset.UtcNow));
            var signing = tenant.Petitions.SignAsync(petition.Id, Sign("Meera Joshi"));
            await Task.Delay(500);
            Assert.False(signing.IsCompleted); // waiting on the petition row
            await tx.CommitAsync();
            var signed = await signing;
            Assert.Equal(WriteStatus.Conflict, signed.Status);
        }
        Assert.Equal(0, await closer.PetitionSignatures.CountAsync(s => s.PetitionId == petition.Id));

        // The other way round: a signature in flight first, then the close; the signature counts and the close still happens.
        var second = await StartAsync(organiser, w.ProjectId);
        Assert.True((await tenant.Petitions.SignAsync(second.Id, Sign("Meera Joshi"))).Ok);
        Assert.True((await organiser.Petitions.CloseAsync(second.Id, "Sent")).Ok);
        Assert.Equal(1, (await organiser.Petitions.GetAsync(second.Id))!.Counts.Total);
    }

    [Fact]
    public async Task Many_signatures_at_once_from_one_member_count_once()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (tenantUser, _t) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        _t.Dispose();
        var petition = await StartAsync(organiser, w.ProjectId);

        var actors = Enumerable.Range(0, 6).Select(_ => As(tenantUser)).ToList();
        try
        {
            var results = await Task.WhenAll(actors.Select(a => a.Petitions.SignAsync(petition.Id, Sign("Meera Joshi"))));
            Assert.Equal(1, results.Count(r => r.Ok));
            Assert.All(results.Where(r => !r.Ok), r => Assert.Equal(WriteStatus.Conflict, r.Status));
        }
        finally
        {
            actors.ForEach(a => a.Dispose());
        }
        Assert.Equal(1, (await organiser.Petitions.GetAsync(petition.Id))!.Counts.Total);
    }

    [Fact]
    public async Task An_organiser_who_left_the_project_cannot_export_the_names()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var (_, tenant) = await ActorAsync(w.ProjectId, MembershipRole.Tenant);
        using var _t = tenant;
        var petition = await StartAsync(organiser, w.ProjectId);
        Assert.True((await tenant.Petitions.SignAsync(petition.Id, Sign("Meera Joshi"))).Ok);
        Assert.NotNull(await organiser.Petitions.ExportCsvAsync(petition.Id));

        Assert.True((await organiser.Members.LeaveAsync(w.ProjectId)).Ok);
        Assert.Null(await organiser.Petitions.ExportCsvAsync(petition.Id));
    }

    [Fact]
    public async Task A_petition_card_is_not_edited_or_deleted_as_a_chat_message()
    {
        var w = await NewWorldAsync();
        var (_, organiser) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = organiser;
        var petition = await StartAsync(organiser, w.ProjectId);
        var card = petition.Discussion.PostId;

        Assert.Equal(WriteStatus.Invalid, (await organiser.Talk.EditAsync(card, "Something else")).Status);
        Assert.Equal(WriteStatus.Invalid, (await organiser.Talk.DeleteAsync(card)).Status);
        var message = await organiser.Places.GetMessageAsync(w.ProjectId, card);
        Assert.NotNull(message);
        Assert.Equal(petition.Title, message.Body);
    }
}
