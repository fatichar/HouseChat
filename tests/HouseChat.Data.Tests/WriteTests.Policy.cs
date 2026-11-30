using HouseChat.Domain;
using HouseChat.Ui.Services;
using HouseChat.Web.Admin;
using HouseChat.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace HouseChat.Data.Tests;

// Topics, the posting policy and the General split (section 3.5).
public sealed partial class WriteTests
{
    private async Task<(User User, Actor Actor)> ActorAsync(long projectId, MembershipRole role, IPostingPolicy? policy = null)
    {
        var user = await MemberAsync(projectId, role);
        return (user, As(user, policy));
    }

    private async Task<TopicAccess?> StoredAsync(long? projectId, string key, MembershipRole role)
    {
        await using var db = fx.NewDb();
        return await db.TopicPolicies.Where(p => p.ProjectId == projectId && p.TopicKey == key && p.Role == role).Select(p => (TopicAccess?)p.Permission).SingleOrDefaultAsync();
    }

    [Fact]
    public async Task Default_policy_in_the_database_matches_the_design_table()
    {
        await using var db = fx.NewDb();
        var rows = await db.TopicPolicies.Where(p => p.ProjectId == null).ToListAsync();
        Assert.Equal(54, rows.Count);
        foreach (var (key, role, permission) in PostingDefaults.Global)
            Assert.Equal(permission, rows.Single(r => r.TopicKey == key && r.Role == role).Permission);

        // A few cells straight from the table in section 3.5.
        var policy = fx.NewPolicy();
        const long anyProject = 1;
        Assert.Equal(TopicAccess.Post, await policy.PermissionAsync(anyProject, "owners", MembershipRole.Buyer));
        Assert.Equal(TopicAccess.Read, await policy.PermissionAsync(anyProject, "owners", MembershipRole.Tenant));
        Assert.Equal(TopicAccess.Ask, await policy.PermissionAsync(anyProject, "progress", MembershipRole.Prospect));
        Assert.Equal(TopicAccess.Read, await policy.PermissionAsync(anyProject, "progress", MembershipRole.Broker));
        Assert.Equal(TopicAccess.Post, await policy.PermissionAsync(anyProject, "house-hunters", MembershipRole.Finance));
        Assert.Equal(TopicAccess.Post, await policy.PermissionAsync(anyProject, "residents", MembershipRole.BuilderRep));
        Assert.Equal([MembershipRole.Buyer], await policy.PetitionStartersAsync(anyProject));
        Assert.Equal([MembershipRole.Buyer, MembershipRole.Tenant, MembershipRole.Prospect], await policy.MaxSignRolesAsync(anyProject));
        Assert.Equal(TopicAccess.Read, await policy.PermissionAsync(anyProject, "no-such-topic", MembershipRole.Buyer));
    }

    [Fact]
    public async Task A_new_project_has_the_new_topics_in_order_and_general_is_gone()
    {
        var w = await NewWorldAsync();
        await using var db = fx.NewDb();
        var keys = await db.Threads.Where(t => t.PlaceId == w.ProjectId).OrderBy(t => t.Sort).Select(t => t.Key).ToListAsync();
        Assert.Equal(["owners", "house-hunters", "progress", "deals", "issues", "reviews", "residents"], keys);

        // The old key is not a topic any more: posting to it is refused, and old links are mapped to Owners.
        var (_, a) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _ = a;
        Assert.Equal(WriteStatus.Invalid, (await a.Talk.PostAsync(new NewPost(w.ProjectId, "general", PostKind.Comment, "hello"))).Status);
        Assert.Equal("owners", ThreadCatalog.Renamed["general"]);
    }

    [Fact]
    public async Task Brokers_post_only_in_house_hunters()
    {
        var w = await NewWorldAsync();
        var (_, broker) = await ActorAsync(w.ProjectId, MembershipRole.Broker);
        using var _ = broker;
        Assert.True((await broker.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "Happy to help with queries"))).Ok);
        foreach (var topic in new[] { "owners", "progress", "deals", "issues" })
            Assert.Equal(WriteStatus.Forbidden, (await broker.Talk.PostAsync(new NewPost(w.ProjectId, topic, PostKind.Comment, "hi"))).Status);
        Assert.Equal(WriteStatus.Forbidden, (await broker.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "issues", "Q?", ["A", "B"]))).Status);
        Assert.Equal(WriteStatus.Forbidden, (await broker.Talk.SaveReviewAsync(new NewReview(w.ProjectId, 5, "Great"))).Status);

        // Read only means replies are refused too.
        var (_, owner) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = owner;
        var root = (await owner.Talk.PostAsync(new NewPost(w.ProjectId, "issues", PostKind.Comment, "Lift is down"))).Value!;
        Assert.Equal(WriteStatus.Forbidden, (await broker.Talk.ReplyAsync(new NewReply(root.Id, "I can fix it"))).Status);

        // What the composer needs: Post in House hunters, Read elsewhere.
        var access = await broker.Members.GetAccessAsync(w.ProjectId);
        Assert.Equal(TopicAccess.Post, access.In("house-hunters"));
        Assert.Equal(TopicAccess.Read, access.In("owners"));
        Assert.Equal(TopicAccess.Read, access.In("issues"));
        Assert.False(access.CanStartPetition);
    }

    [Fact]
    public async Task Prospects_may_only_ask_in_construction_and_reply_under_their_own_questions()
    {
        var w = await NewWorldAsync();
        var (_, prospect) = await ActorAsync(w.ProjectId, MembershipRole.Prospect);
        using var _ = prospect;
        var (_, owner) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _o = owner;

        var access = await prospect.Members.GetAccessAsync(w.ProjectId);
        Assert.Equal(TopicAccess.Ask, access.In("progress"));
        Assert.Equal(TopicAccess.Read, access.In("deals"));

        Assert.Equal(WriteStatus.Forbidden, (await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Comment, "When is possession?"))).Status);
        Assert.Equal(WriteStatus.Forbidden, (await prospect.Talk.CreatePollAsync(new NewPoll(w.ProjectId, "progress", "Q?", ["A", "B"]))).Status);
        var asked = await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Question, "When is possession?"));
        Assert.True(asked.Ok, asked.Error);
        Assert.Equal(PostKind.Question, asked.Value!.Kind);

        // The owner answers; the prospect may follow up under their own question but not join other threads.
        var answer = await owner.Talk.ReplyAsync(new NewReply(asked.Value.Id, "Dec 2026 per RERA"));
        Assert.True(answer.Ok, answer.Error);
        Assert.True((await prospect.Talk.ReplyAsync(new NewReply(asked.Value.Id, "Thanks, and the parking?"))).Ok);
        var ownersUpdate = (await owner.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Comment, "Slab 14 cast today"))).Value!;
        Assert.Equal(WriteStatus.Forbidden, (await prospect.Talk.ReplyAsync(new NewReply(ownersUpdate.Id, "Nice"))).Status);
        var othersQuestion = (await owner.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Question, "Anyone know the lift brand?"))).Value!;
        Assert.Equal(WriteStatus.Forbidden, (await prospect.Talk.ReplyAsync(new NewReply(othersQuestion.Id, "No idea"))).Status);

        // Full posting in House hunters.
        Assert.True((await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "house-hunters", PostKind.Comment, "Visiting Saturday"))).Ok);
        Assert.Equal(WriteStatus.Forbidden, (await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "owners", PostKind.Question, "Is it noisy?"))).Status);
    }

    [Fact]
    public async Task Property_pages_ignore_the_policy()
    {
        var w = await NewWorldAsync();
        var (_, homeId, _) = await OwnerWithPrivateHomeAsync(w);
        using (var o = As(await HomeOwnerAsync(homeId))) Assert.True((await o.Home.PublishAsync(homeId)).Ok);

        // A broker and a prospect (read only or ask only in the project) post freely on the flat's own page.
        foreach (var role in new[] { MembershipRole.Broker, MembershipRole.Prospect, MembershipRole.Finance })
        {
            var user = await MemberAsync(homeId, role);
            using var a = As(user);
            Assert.True((await a.Talk.PostAsync(new NewPost(homeId, null, PostKind.Comment, "Hello from a " + role))).Ok);
            Assert.True((await a.Talk.PostAsync(new NewPost(homeId, null, PostKind.Question, "Is it quiet?"))).Ok);
            Assert.Equal(TopicAccess.Post, (await a.Members.GetAccessAsync(homeId)).In("main"));
        }
    }

    private async Task<User> HomeOwnerAsync(long homeId)
    {
        await using var db = fx.NewDb();
        var uid = await db.UnitClaims.Where(c => db.ProjectUnits.Any(u => u.Id == c.UnitId && u.HomePlaceId == homeId)).Select(c => c.UserId).FirstAsync();
        return await db.Users.SingleAsync(u => u.Id == uid);
    }

    [Fact]
    public async Task A_policy_change_applies_at_once_and_old_posts_stay()
    {
        var w = await NewWorldAsync();
        var policy = fx.NewPolicy(); // shared by the console and the member, like the one app-wide cache
        var (_, prospect) = await ActorAsync(w.ProjectId, MembershipRole.Prospect, policy);
        using var _ = prospect;
        await using var adminDb = fx.NewDb();
        var admin = new AdminService(adminDb, policy);

        var question = await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Question, "Any update?"));
        Assert.True(question.Ok);
        Assert.Equal(WriteStatus.Forbidden, (await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Comment, "Visited today"))).Status);

        try
        {
            // Prospects may post in Construction from now on.
            var grid = await admin.GetPolicyAsync();
            grid.Single(r => r.Key == "progress").Cells[MembershipRole.Prospect] = TopicAccess.Post;
            await admin.SavePolicyAsync(grid);
            Assert.True((await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Comment, "Visited today"))).Ok);

            // Then Read only: the earlier posts stay, but new ones (and replies) stop.
            grid = await admin.GetPolicyAsync();
            grid.Single(r => r.Key == "progress").Cells[MembershipRole.Prospect] = TopicAccess.Read;
            await admin.SavePolicyAsync(grid);
            Assert.Equal(WriteStatus.Forbidden, (await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Question, "Another?"))).Status);
            Assert.Equal(WriteStatus.Forbidden, (await prospect.Talk.ReplyAsync(new NewReply(question.Value!.Id, "Following up"))).Status);
            Assert.Equal(2, (await prospect.Places.GetChatAsync(w.ProjectId, "progress")).Count(m => !m.Deleted));
        }
        finally
        {
            var grid = await admin.GetPolicyAsync();
            grid.Single(r => r.Key == "progress").Cells[MembershipRole.Prospect] = TopicAccess.Ask;
            await admin.SavePolicyAsync(grid);
        }
        Assert.Equal(TopicAccess.Ask, await StoredAsync(null, "progress", MembershipRole.Prospect));
    }

    [Fact]
    public async Task The_console_grid_keeps_petition_rows_to_allowed_or_not_and_never_lets_officials_sign()
    {
        await using var db = fx.NewDb();
        var policy = fx.NewPolicy();
        var admin = new AdminService(db, policy);
        var grid = await admin.GetPolicyAsync();
        Assert.Equal(["owners", "house-hunters", "progress", "deals", "issues", "reviews", "residents", "petition.start", "petition.sign"], grid.Select(r => r.Key));
        Assert.Equal(6, grid[0].Cells.Count);
        Assert.Equal([false, false, false, false, false, false, false, true, true], grid.Select(r => r.IsPetition));

        try
        {
            grid.Single(r => r.Key == "petition.sign").Cells[MembershipRole.Finance] = TopicAccess.Post;
            grid.Single(r => r.Key == "petition.sign").Cells[MembershipRole.BuilderRep] = TopicAccess.Post;
            grid.Single(r => r.Key == "petition.start").Cells[MembershipRole.Tenant] = TopicAccess.Ask; // not a petition value: stored as not allowed
            grid.Single(r => r.Key == "petition.start").Cells[MembershipRole.Prospect] = TopicAccess.Post;
            await admin.SavePolicyAsync(grid);
            Assert.Equal(TopicAccess.Read, await StoredAsync(null, "petition.sign", MembershipRole.Finance));
            Assert.Equal(TopicAccess.Read, await StoredAsync(null, "petition.start", MembershipRole.Tenant));
            Assert.DoesNotContain(MembershipRole.Finance, await policy.MaxSignRolesAsync(1));
            Assert.DoesNotContain(MembershipRole.BuilderRep, await policy.MaxSignRolesAsync(1));
            Assert.Equal([MembershipRole.Buyer, MembershipRole.Prospect], await policy.PetitionStartersAsync(1));
        }
        finally
        {
            grid = await admin.GetPolicyAsync();
            grid.Single(r => r.Key == "petition.start").Cells[MembershipRole.Prospect] = TopicAccess.Read;
            await admin.SavePolicyAsync(grid);
        }
    }

    [Fact]
    public async Task A_project_override_beats_the_global_policy_for_that_project_only()
    {
        var w = await NewWorldAsync();
        var (_, prospect) = await ActorAsync(w.ProjectId, MembershipRole.Prospect);
        using var _ = prospect;
        var (_, buyer) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _b = buyer;
        var (_, prospectElsewhere) = await ActorAsync(w.OtherProjectId, MembershipRole.Prospect);
        using var _e = prospectElsewhere;

        await using (var db = fx.NewDb())
        {
            // Per-project cells: prospects may post in Construction here, and buyers may only read Owners here.
            db.TopicPolicies.Add(new TopicPolicy { ProjectId = w.ProjectId, TopicKey = "progress", Role = MembershipRole.Prospect, Permission = TopicAccess.Post });
            db.TopicPolicies.Add(new TopicPolicy { ProjectId = w.ProjectId, TopicKey = "owners", Role = MembershipRole.Buyer, Permission = TopicAccess.Read });
            await db.SaveChangesAsync();

            // The same cell can't be stored twice, global rows (no project) included.
            db.TopicPolicies.Add(new TopicPolicy { ProjectId = w.ProjectId, TopicKey = "progress", Role = MembershipRole.Prospect, Permission = TopicAccess.Ask });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            db.TopicPolicies.Add(new TopicPolicy { ProjectId = null, TopicKey = "progress", Role = MembershipRole.Prospect, Permission = TopicAccess.Post });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        prospect.Policy.Invalidate();
        buyer.Policy.Invalidate();
        prospectElsewhere.Policy.Invalidate();

        Assert.True((await prospect.Talk.PostAsync(new NewPost(w.ProjectId, "progress", PostKind.Comment, "Site visit done"))).Ok);
        Assert.Equal(WriteStatus.Forbidden, (await prospectElsewhere.Talk.PostAsync(new NewPost(w.OtherProjectId, "progress", PostKind.Comment, "Site visit done"))).Status);
        Assert.Equal(WriteStatus.Forbidden, (await buyer.Talk.PostAsync(new NewPost(w.ProjectId, "owners", PostKind.Comment, "Hello owners"))).Status);
        Assert.Equal(TopicAccess.Read, (await buyer.Members.GetAccessAsync(w.ProjectId)).In("owners"));
        Assert.Equal(TopicAccess.Post, (await prospect.Members.GetAccessAsync(w.ProjectId)).In("progress"));
    }

    [Fact]
    public async Task Residents_stays_hidden_until_the_project_is_ready_or_a_moderator_turns_it_on()
    {
        var w = await NewWorldAsync();
        var (_, buyer) = await ActorAsync(w.ProjectId, MembershipRole.Buyer);
        using var _ = buyer;
        await using var adminDb = fx.NewDb();
        var admin = new AdminService(adminDb);

        async Task<PlaceDetail> PageAsync() => (await buyer.Places.FindAsync(w.Slug)).Place!;

        var page = await PageAsync();
        Assert.DoesNotContain(page.Threads, t => t.Key == "residents");
        Assert.Equal(6, page.Threads.Count);
        Assert.Empty(await buyer.Places.GetChatAsync(w.ProjectId, "residents"));
        Assert.Equal(WriteStatus.Forbidden, (await buyer.Talk.PostAsync(new NewPost(w.ProjectId, "residents", PostKind.Comment, "Hello neighbours"))).Status);
        Assert.False((await buyer.Members.GetAccessAsync(w.ProjectId)).Topics!.ContainsKey("residents"));

        // A moderator turns it on for a project handing over in phases.
        var form = (await admin.GetProjectAsync(w.ProjectId))!;
        Assert.False(form.ResidentsEnabled);
        form.ResidentsEnabled = true;
        Assert.True((await admin.SaveProjectAsync(form)).Ok);
        page = await PageAsync();
        Assert.Contains(page.Threads, t => t.Key == "residents");
        Assert.Equal(["owners", "house-hunters", "progress", "deals", "issues", "reviews", "residents"], page.Threads.Select(t => t.Key));
        var posted = await buyer.Talk.PostAsync(new NewPost(w.ProjectId, "residents", PostKind.Comment, "Hello neighbours"));
        Assert.True(posted.Ok, posted.Error);
        Assert.Equal(TopicAccess.Post, (await buyer.Members.GetAccessAsync(w.ProjectId)).In("residents"));
        Assert.Single(await buyer.Places.GetChatAsync(w.ProjectId, "residents"));

        // Off again: hidden, and its post stays out of the counts.
        form.ResidentsEnabled = false;
        Assert.True((await admin.SaveProjectAsync(form)).Ok);
        Assert.DoesNotContain((await PageAsync()).Threads, t => t.Key == "residents");
        Assert.Empty(await buyer.Places.GetChatAsync(w.ProjectId, "residents"));
        Assert.Null(await buyer.Places.GetMessageAsync(w.ProjectId, posted.Value!.Id));

        // Ready to move opens it by itself.
        form.Status = PlaceStatus.Ready;
        Assert.True((await admin.SaveProjectAsync(form)).Ok);
        Assert.Contains((await PageAsync()).Threads, t => t.Key == "residents");
        Assert.Single(await buyer.Places.GetChatAsync(w.ProjectId, "residents"));
    }

    /// <summary>
    /// The M25 data step: General's posts and replies go to Owners when the top-level author is an existing buyer of that project
    /// (their role there, not elsewhere), otherwise to House hunters, and then General is gone. Runs the real migrations on a
    /// scratch database: first up to M2, then the rest.
    /// </summary>
    [Fact]
    public async Task The_general_split_moves_posts_by_the_authors_role_and_removes_general()
    {
        var name = "m25split_" + Guid.NewGuid().ToString("N")[..8];
        var cs = new NpgsqlConnectionStringBuilder(fx.ConnectionString) { Pooling = false };
        await using (var admin = new NpgsqlConnection(cs.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", admin);
            await create.ExecuteNonQueryAsync();
        }
        cs.Database = name;
        var options = new DbContextOptionsBuilder<HouseChatDb>();
        DataServiceCollectionExtensions.Configure(options, cs.ConnectionString);
        await using var db = new HouseChatDb(options.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261130110500_M2ClaimApproval");

        const string old = """
            INSERT INTO users (id, firebase_uid, display_name, handle, is_moderator, created_at) OVERRIDING SYSTEM VALUE VALUES
                (1, 'u1', 'Buyer here', 'u1', false, now()), (2, 'u2', 'Prospect here', 'u2', false, now()), (3, 'u3', 'Left the project', 'u3', false, now());
            INSERT INTO localities (id, name, city, slug) OVERRIDING SYSTEM VALUE VALUES (1, 'Splitville', 'Pune', 'splitville');
            INSERT INTO places (id, kind, canonical_key, public_slug, name, locality_id, source, verified, created_at) OVERRIDING SYSTEM VALUE VALUES
                (10, 'Project', 'k10', 'one', 'One', 1, 'User', false, now()), (11, 'Project', 'k11', 'two', 'Two', 1, 'User', false, now());
            INSERT INTO threads (id, place_id, key, title, blurb, sort) OVERRIDING SYSTEM VALUE VALUES
                (100, 10, 'general', 'General', '', 0), (101, 10, 'progress', 'Construction and handover', '', 1), (102, 10, 'deals', 'Group deals', '', 2),
                (103, 10, 'issues', 'Issues and maintenance', '', 3), (104, 10, 'reviews', 'Reviews', '', 4),
                (110, 11, 'general', 'General', '', 0), (111, 11, 'progress', 'Construction and handover', '', 1);
            INSERT INTO memberships (user_id, place_id, role, created_at) VALUES
                (1, 10, 'Buyer', now()), (2, 10, 'Prospect', now()), (1, 11, 'Prospect', now()), (2, 11, 'Buyer', now());
            INSERT INTO posts (id, thread_id, place_id, user_id, parent_id, kind, body, created_at) OVERRIDING SYSTEM VALUE VALUES
                (1000, 100, 10, 1, NULL, 'Comment', 'from a buyer', now()),
                (1001, 100, 10, 2, 1000, 'Comment', 'prospect replies to a buyer', now()),
                (1002, 100, 10, 2, NULL, 'Question', 'from a prospect', now()),
                (1003, 100, 10, 1, 1002, 'Comment', 'buyer replies to a prospect', now()),
                (1004, 100, 10, 3, NULL, 'Comment', 'from someone who left', now()),
                (1005, 101, 10, 1, NULL, 'Update', 'stays in Construction', now()),
                (1006, 110, 11, 1, NULL, 'Comment', 'same person, only a prospect on project two', now()),
                (1007, 110, 11, 2, NULL, 'Comment', 'a buyer on project two', now());
            """;
        await db.Database.ExecuteSqlRawAsync(old);

        await migrator.MigrateAsync();

        async Task<string> ThreadOfAsync(long postId) =>
            await db.Posts.Where(p => p.Id == postId).Join(db.Threads, p => p.ThreadId, t => t.Id, (_, t) => t.Key).SingleAsync();
        Assert.Equal("owners", await ThreadOfAsync(1000));
        Assert.Equal("owners", await ThreadOfAsync(1001)); // a reply follows the top-level author
        Assert.Equal("house-hunters", await ThreadOfAsync(1002));
        Assert.Equal("house-hunters", await ThreadOfAsync(1003));
        Assert.Equal("house-hunters", await ThreadOfAsync(1004)); // no membership: house hunters
        Assert.Equal("progress", await ThreadOfAsync(1005));
        Assert.Equal("house-hunters", await ThreadOfAsync(1006)); // role is per project
        Assert.Equal("owners", await ThreadOfAsync(1007));

        Assert.False(await db.Threads.AnyAsync(t => t.Key == "general"));
        Assert.Equal("owners,house-hunters,progress,deals,issues,reviews,residents",
            string.Join(',', await db.Threads.Where(t => t.PlaceId == 10).OrderBy(t => t.Sort).Select(t => t.Key).ToListAsync()));
        Assert.Equal("owners,house-hunters,progress,residents",
            string.Join(',', await db.Threads.Where(t => t.PlaceId == 11).OrderBy(t => t.Sort).Select(t => t.Key).ToListAsync()));
        Assert.False(await db.Places.AnyAsync(p => p.ResidentsEnabled));
        Assert.Equal(54, await db.TopicPolicies.CountAsync(p => p.ProjectId == null));

        // Running it back puts General back and moves the three topics' posts into it.
        await migrator.MigrateAsync("20261130110500_M2ClaimApproval");
        var keys = await db.Database.SqlQueryRaw<string>("SELECT t.key AS \"Value\" FROM threads t WHERE t.place_id = 10 ORDER BY t.key").ToListAsync();
        Assert.Equal(["deals", "general", "issues", "progress", "reviews"], keys);
        var homeOf1000 = await db.Database.SqlQueryRaw<string>("SELECT t.key AS \"Value\" FROM posts p JOIN threads t ON t.id = p.thread_id WHERE p.id = 1000").SingleAsync();
        Assert.Equal("general", homeOf1000);
    }
}
