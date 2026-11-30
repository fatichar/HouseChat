using System.Text.Json;
using System.Text.RegularExpressions;
using HouseChat.Data.Seeding;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using HouseChat.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data.Tests;

/// <summary>Its own Postgres container, loaded once with the development sample file.</summary>
public sealed class SampleFixture : IAsyncLifetime
{
    public PostgresFixture Pg { get; } = new();
    public SeedFile Seed { get; private set; } = new();
    public static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    public async Task InitializeAsync()
    {
        await Pg.InitializeAsync();
        Seed = await Seeder.LoadAsync(Path.Combine(AppContext.BaseDirectory, "seed", "sample-pune.json"));
        await using var db = Pg.NewDb();
        await Seeder.ApplyAsync(db, Seed, Now);
    }

    public Task DisposeAsync() => Pg.DisposeAsync();
}

public partial class ReadSideTests(SampleFixture fx) : IClassFixture<SampleFixture>
{
    private async Task<FeedPage> FeedAsync(FeedQuery q)
    {
        await using var db = fx.Pg.NewDb();
        return await new FeedService(db).GetFeedAsync(q);
    }

    private async Task<T> WithPlacesAsync<T>(Func<PlaceService, Task<T>> f)
    {
        await using var db = fx.Pg.NewDb();
        return await f(new PlaceService(db));
    }

    private static async Task<PlaceDetail> OpenAsync(PlaceService s, string slug) =>
        (await s.FindAsync(slug)).Place ?? throw new InvalidOperationException($"No page {slug}");

    [Fact]
    public async Task Seeding_again_changes_nothing()
    {
        await using var db = fx.Pg.NewDb();
        var before = (await db.Places.CountAsync(), await db.Posts.CountAsync(), await db.PlaceFacts.CountAsync(), await db.Reactions.CountAsync());
        var again = await Seeder.ApplyAsync(db, fx.Seed, SampleFixture.Now);
        Assert.Equal(new SeedResult(0, 0, 0), again);
        Assert.Equal(before, (await db.Places.CountAsync(), await db.Posts.CountAsync(), await db.PlaceFacts.CountAsync(), await db.Reactions.CountAsync()));
    }

    [Fact]
    public async Task Feed_puts_the_most_recently_active_place_first()
    {
        var feed = await FeedAsync(new FeedQuery());
        var first = feed.Items[0];
        Assert.Equal("Riverstone Heights", first.Title);
        Assert.Equal("anita", first.Latest?.AuthorHandle); // latest top-level post; replies don't become the snippet
        Assert.Equal(["kharadi", "wagholi", "hinjewadi"], feed.Localities.Select(l => l.Slug));
    }

    [Fact]
    public async Task Feed_shows_projects_or_homes_never_both()
    {
        var projects = await FeedAsync(new FeedQuery());
        Assert.All(projects.Items, c => Assert.Equal(PlaceKind.Project, c.Kind));
        Assert.Equal(8, projects.Items.Count);

        var homes = await FeedAsync(new FeedQuery(Kind: FeedKind.Homes));
        Assert.All(homes.Items, c => Assert.Equal(PlaceKind.Property, c.Kind));
        Assert.Equal(4, homes.Items.Count);
        Assert.All(homes.Items, c => Assert.NotNull(c.ParentTitle));
        Assert.Equal([("kharadi", 4)], homes.Localities.Select(l => (l.Slug, l.Places)));
    }

    [Fact]
    public async Task Featured_mixes_projects_and_homes_in_rank_order_with_photos()
    {
        await using var db = fx.Pg.NewDb();
        var featured = await new FeedService(db).GetFeaturedAsync("Pune");
        Assert.Equal(
            ["Riverstone Heights", "Tower C · floor 12 · 3 BHK", "Monsoon Courtyard", "Tower A · floor 7 · 2 BHK", "Copperleaf Towers", "Banyan Square"],
            featured.Select(f => f.Title));
        Assert.Contains(featured, f => f.Kind == PlaceKind.Property);
        Assert.All(featured, f => Assert.NotNull(f.PhotoUrl));
        Assert.Empty(await new FeedService(db).GetFeaturedAsync("Mumbai"));
    }

    [Fact]
    public async Task Builder_spellings_in_seed_data_become_one_builder()
    {
        await using var db = fx.Pg.NewDb();
        Assert.Equal(["Demo Buildcon", "Example Realty", "Placeholder Infra", "Sample Developers"],
            await db.Builders.OrderBy(b => b.Name).Select(b => b.Name).ToListAsync());
    }

    [Fact]
    public async Task Joint_venture_lists_lead_first_and_flats_show_their_projects_builders()
    {
        var copperleaf = await WithPlacesAsync(s => OpenAsync(s, "copperleaf-towers-hinjewadi"));
        Assert.Equal([("Sample Developers", null), ("Example Realty", "JV partner")], copperleaf.Builders!.Select(b => (b.Name, b.Role)));
        Assert.Equal("Sample Developers, Example Realty", copperleaf.Builder);

        var flat = await WithPlacesAsync(async s =>
        {
            var units = await s.GetUnitsAsync((await OpenAsync(s, "riverstone-heights-kharadi")).Id);
            return await OpenAsync(s, units[0].Slug);
        });
        Assert.Equal(["Sample Developers"], flat.Builders!.Select(b => b.Name));
    }

    [Fact]
    public async Task Builder_page_lists_projects_and_their_record()
    {
        await using var db = fx.Pg.NewDb();
        var services = new BuilderService(db);
        var sample = (await services.FindAsync("sample-developers")).Builder!;
        Assert.Equal(["Riverstone Heights", "Copperleaf Towers"], sample.Projects.Select(p => p.Title));
        Assert.All(sample.Projects, p => Assert.True(p.Lead));
        Assert.Equal(1, sample.Delayed); // Riverstone has a revised completion date
        Assert.Equal("Jun 2027", sample.Projects[0].RevisedCompletion);
        Assert.Equal(1, sample.RatedProjects);

        var example = (await services.FindAsync("example-realty")).Builder!;
        var jv = example.Projects.Single(p => p.Title == "Copperleaf Towers");
        Assert.False(jv.Lead);
        Assert.Equal("JV partner", jv.Role);
        Assert.Same(BuilderLookup.Missing, await services.FindAsync("no-such-builder"));
    }

    [Fact]
    public async Task Search_offers_builders_above_projects()
    {
        var feed = await FeedAsync(new FeedQuery("example realty"));
        Assert.Equal([("Example Realty", 3)], feed.Builders!.Select(b => (b.Name, b.Projects)));
        Assert.Equal(["Copperleaf Towers", "Saffron Skyline", "Tamarind Grove"], feed.Items.Select(c => c.Title).Order());
        Assert.Empty((await FeedAsync(new FeedQuery("tamarind"))).Builders!);
    }

    [Fact]
    public async Task Cities_come_from_localities_and_filter_the_feed()
    {
        await using var db = fx.Pg.NewDb();
        var feeds = new FeedService(db);
        Assert.Equal(["Pune"], await feeds.GetCitiesAsync());
        Assert.Equal(8, (await feeds.GetFeedAsync(new FeedQuery(City: "Pune"))).Items.Count);
        var elsewhere = await feeds.GetFeedAsync(new FeedQuery(City: "Mumbai"));
        Assert.Empty(elsewhere.Items);
        Assert.Empty(elsewhere.Localities);
    }

    [Fact]
    public async Task Feed_filters_by_stage_and_locality()
    {
        var building = await FeedAsync(new FeedQuery(Status: StatusFilter.UnderConstruction));
        Assert.Equal(7, building.Items.Count);
        Assert.All(building.Items, c => Assert.Equal(PlaceStatus.UnderConstruction, c.Status));

        var ready = await FeedAsync(new FeedQuery(Status: StatusFilter.Ready));
        Assert.Equal(["Banyan Square"], ready.Items.Select(c => c.Title));

        var readyHomes = await FeedAsync(new FeedQuery(Kind: FeedKind.Homes, Status: StatusFilter.Ready));
        Assert.Empty(readyHomes.Items);

        var wagholi = await FeedAsync(new FeedQuery(Locality: "wagholi"));
        Assert.Equal(["Indigo Fields", "Peacock Meadows"], wagholi.Items.Select(c => c.Title).Order());
    }

    [Theory]
    [InlineData("Example Realty", new[] { "Copperleaf Towers", "Saffron Skyline", "Tamarind Grove" })] // Copperleaf: JV partner
    [InlineData("tamarnd grove", new[] { "Tamarind Grove" })]
    [InlineData("p0000000-0003", new[] { "Monsoon Courtyard" })]
    [InlineData("hinjewadi", new[] { "Copperleaf Towers" })]
    [InlineData("100%_", new string[0])]
    public async Task Search_matches_name_builder_locality_and_rera(string q, string[] expected)
    {
        var feed = await FeedAsync(new FeedQuery(q));
        Assert.Equal(expected, feed.Items.Select(c => c.Title).Order());
    }

    [Fact]
    public async Task Project_page_has_rating_threads_and_builder_badge()
    {
        var p = await WithPlacesAsync(s => OpenAsync(s, "riverstone-heights-kharadi"));
        Assert.Equal(PlaceKind.Project, p.Kind);
        Assert.Equal(3, p.ReviewCount);
        Assert.Equal((4 + 3 + 4) / 3.0, p.Rating!.Value, 3);
        Assert.Equal("62%", p.WorkDone?.Value);
        Assert.Equal(3, p.UnitCount);
        Assert.Equal([OfficialKind.Builder], p.Officials);
        Assert.Equal(["owners", "house-hunters", "progress", "deals", "issues", "reviews"], p.Threads.Select(t => t.Key));
        Assert.Equal(4, p.Threads.Single(t => t.Key == "progress").PostCount);
        Assert.Equal(["Overview", "Construction", "Legal", "Amenities"], p.Facts.Select(g => g.Name));
    }

    [Fact]
    public async Task Posts_come_newest_first_with_one_level_of_replies_and_badges()
    {
        var posts = await WithPlacesAsync(async s =>
        {
            var p = await OpenAsync(s, "riverstone-heights-kharadi");
            return await s.GetPostsAsync(p.Id, "progress");
        });
        Assert.Equal(["anita", "devika"], posts.Select(x => x.Author.Handle));
        var top = posts[0];
        Assert.Equal(MembershipRole.Buyer, top.Author.Role);
        Assert.Equal(4, top.Helpful);
        Assert.Equal(["sample_devs", "vikram"], top.Replies.Select(r => r.Author.Handle));
        Assert.Equal(OfficialKind.Builder, top.Replies[0].Author.Official);
        Assert.All(top.Replies, r => Assert.Empty(r.Replies));
    }

    [Fact]
    public async Task Chat_is_oldest_first_and_replies_quote_what_they_answer()
    {
        var chat = await WithPlacesAsync(async s => await s.GetChatAsync((await OpenAsync(s, "riverstone-heights-kharadi")).Id, "progress"));
        Assert.Equal(["devika", "anita", "sample_devs", "vikram"], chat.Select(m => m.Author.Handle));
        Assert.True(chat.Zip(chat.Skip(1)).All(p => p.First.CreatedAt <= p.Second.CreatedAt));
        Assert.Null(chat[0].Quote);
        Assert.Equal("anita", chat[2].Quote?.AuthorHandle);
        Assert.StartsWith("Tower C slab 14", chat[2].Quote!.Body, StringComparison.Ordinal);
        Assert.Equal(OfficialKind.Builder, chat[2].Author.Official);
        Assert.Equal(4, chat[1].Helpful);
        Assert.Equal(["/seed-media/construction-2.svg", "/seed-media/exterior-1.svg", "/seed-media/garden-1.svg"], chat[0].Photos!.Select(x => x.Url));
        Assert.Equal("Slab 14, Tower C", Assert.Single(chat[1].Photos!).Caption);
        Assert.Empty(chat[3].Photos!);
    }

    [Fact]
    public async Task Every_project_has_a_photo_carousel()
    {
        var feed = await FeedAsync(new FeedQuery());
        foreach (var card in feed.Items)
        {
            var p = await WithPlacesAsync(s => OpenAsync(s, card.Slug));
            Assert.True(p.Photos!.Count >= 2, $"{p.Title} has {p.Photos.Count} photos");
        }
    }

    [Fact]
    public async Task Topics_show_their_latest_message_including_replies()
    {
        var p = await WithPlacesAsync(s => OpenAsync(s, "riverstone-heights-kharadi"));
        var progress = p.Threads.Single(t => t.Key == "progress");
        Assert.Equal("vikram", progress.Latest?.AuthorHandle);
        Assert.Equal("sana", p.Threads.Single(t => t.Key == "reviews").Latest?.AuthorHandle);
        Assert.All(p.Threads, t => Assert.Equal(t.PostCount > 0, t.Latest is not null));
    }

    [Fact]
    public async Task Flat_page_filters_by_post_kind_and_shows_owner()
    {
        var (flat, reviews, questions) = await WithPlacesAsync(async s =>
        {
            var units = await s.GetUnitsAsync((await OpenAsync(s, "riverstone-heights-kharadi")).Id);
            var slug = units.Single(u => u.Title == "Tower C · floor 12 · 3 BHK").Slug;
            var f = await OpenAsync(s, slug);
            return (f, await s.GetPostsAsync(f.Id, kind: PostKind.Review), await s.GetPostsAsync(f.Id, kind: PostKind.Question));
        });
        Assert.Equal("Riverstone Heights", flat.Parent?.Title);
        Assert.Equal("P00000000001", flat.ReraId);
        Assert.Equal([OfficialKind.Owner], flat.Officials);
        Assert.Equal(["main"], flat.Threads.Select(t => t.Key));
        Assert.Equal(PostKind.Review, Assert.Single(reviews).Kind);
        Assert.Equal(OfficialKind.Owner, reviews[0].Replies.Single().Author.Official);
        Assert.Equal("meera", Assert.Single(questions).Author.Handle);
        Assert.Equal(["Living room", "View from the balcony", "Main bedroom", "Kitchen", "Bathroom"], flat.Photos!.Select(x => x.Caption));
        Assert.All(flat.Photos!, x => Assert.StartsWith("/seed-media/", x.Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task People_are_counted_by_role_not_listed()
    {
        var people = await WithPlacesAsync(async s => await s.GetPeopleAsync((await OpenAsync(s, "riverstone-heights-kharadi")).Id));
        Assert.Equal(new RoleCount(MembershipRole.Buyer, 4), people.Roles[0]);
        Assert.Equal(7, people.Roles.Sum(r => r.Count));
    }

    [Fact]
    public async Task Merged_and_renamed_pages_redirect_to_the_survivor()
    {
        await using var db = fx.Pg.NewDb();
        var kharadi = await db.Localities.SingleAsync(l => l.Slug == "kharadi");
        var dupe = Place.NewProject("River Stone Hts Old Listing", kharadi);
        db.Places.Add(dupe);
        await db.SaveChangesAsync();
        var survivor = await db.Places.SingleAsync(p => p.PublicSlug == "riverstone-heights-kharadi");
        dupe.MergedIntoId = survivor.Id;
        db.PlaceAliases.Add(new PlaceAlias { Slug = "riverstone-hts-kharadi", PlaceId = dupe.Id });
        await db.SaveChangesAsync();

        var s = new PlaceService(db);
        Assert.Equal(survivor.PublicSlug, (await s.FindAsync(dupe.PublicSlug)).RedirectToSlug);
        Assert.Equal(survivor.PublicSlug, (await s.FindAsync("riverstone-hts-kharadi")).RedirectToSlug);
        Assert.Same(PlaceLookup.Missing, await s.FindAsync("no-such-place"));

        var feed = await new FeedService(db).GetFeedAsync(new FeedQuery("River Stone Hts Old"));
        Assert.DoesNotContain(feed.Items, c => c.Slug == dupe.PublicSlug);
    }

    /// <summary>The flat number must not leave the data layer through any read the UI makes.</summary>
    [Fact]
    public async Task No_read_model_contains_a_flat_number()
    {
        await using var db = fx.Pg.NewDb();
        var flats = await db.Places.Where(p => p.UnitNoPrivate != null).Select(p => new { p.Id, p.PublicSlug, p.ParentId, p.UnitNoPrivate }).ToListAsync();
        Assert.NotEmpty(flats);
        var places = new PlaceService(db);
        var outputs = new List<object>
        {
            await new FeedService(db).GetFeedAsync(new FeedQuery()),
            await new FeedService(db).GetFeedAsync(new FeedQuery(Kind: FeedKind.Homes)),
            await new FeedService(db).GetFeedAsync(new FeedQuery("riverstone", FeedKind.Homes)),
        };
        foreach (var f in flats)
        {
            outputs.Add(await places.FindAsync(f.PublicSlug));
            outputs.Add(await places.GetPostsAsync(f.Id));
            outputs.Add(await places.GetChatAsync(f.Id, "main"));
            outputs.Add(await places.GetUnitsAsync(f.ParentId!.Value));
            outputs.Add(await places.GetPeopleAsync(f.Id));
            // Write-side read models, for a signed-out viewer and for a member of the page.
            var firstMessage = await db.Posts.Where(p => p.PlaceId == f.Id && p.DeletedAt == null).Select(p => (long?)p.Id).FirstOrDefaultAsync();
            if (firstMessage is { } mid) outputs.Add((object?)await places.GetMessageAsync(f.Id, mid) ?? "none");
            outputs.Add(await new MembershipService(db, new FixedUser(null), fx.Pg.NewPolicy()).GetAccessAsync(f.Id));
            var member = await db.Memberships.Where(m => m.PlaceId == f.Id).Select(m => (long?)m.UserId).FirstOrDefaultAsync();
            if (member is { } uid)
            {
                var asMember = new FixedUser(uid);
                outputs.Add(await new MembershipService(db, asMember, fx.Pg.NewPolicy()).GetAccessAsync(f.Id));
                outputs.Add(await new ProfileService(db, asMember).GetMyPagesAsync());
                outputs.Add((object?)await new HomeService(db, asMember, new Web.Admin.MediaStore(Path.Combine(Path.GetTempPath(), "hc-readside"))).GetAsync(f.Id) ?? "none");
            }
        }

        // Timestamps carry fractional seconds that could contain any digits; drop them first.
        var json = Timestamp().Replace(JsonSerializer.Serialize(outputs), "\"<time>\"");
        foreach (var f in flats)
            Assert.DoesNotContain(f.UnitNoPrivate!, json, StringComparison.Ordinal);
        Assert.DoesNotContain("UnitNo", json, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The unit list holds flat numbers for moderators. They appear in the console's unit list and nowhere else:
    /// not in any read model the members' UI uses, and not in the console's other lists or the import result.
    /// </summary>
    [Fact]
    public async Task Unit_list_flat_numbers_appear_only_in_the_moderator_unit_list()
    {
        await using var db = fx.Pg.NewDb();
        var admin = new Web.Admin.AdminService(db);
        var riverstone = await db.Places.SingleAsync(p => p.PublicSlug == "riverstone-heights-kharadi");
        var units = await db.ProjectUnits.Where(u => u.ProjectId == riverstone.Id).ToListAsync();
        Assert.True(units.Count >= 60);
        var flatNumbers = units.Select(u => u.UnitNoPrivate).Where(n => n.Length >= 4 && n.All(char.IsDigit)).ToList();
        Assert.NotEmpty(flatNumbers);

        var places = new PlaceService(db);
        var outputs = new List<object>
        {
            await new FeedService(db).GetFeedAsync(new FeedQuery()),
            await new FeedService(db).GetFeedAsync(new FeedQuery("riverstone")),
            await new FeedService(db).GetFeaturedAsync(),
            await new BuilderService(db).FindAsync("sample-developers"),
            await places.FindAsync(riverstone.PublicSlug),
            await places.GetUnitsAsync(riverstone.Id),
            await places.GetPeopleAsync(riverstone.Id),
            await places.GetPostsAsync(riverstone.Id),
            // The console's other lists and results.
            await admin.ListPlacesAsync(null, null),
            await admin.GetProjectAsync(riverstone.Id) ?? throw new InvalidOperationException(),
            await admin.ImportAsync(fx.Seed),
        };
        foreach (var thread in new[] { "house-hunters", "progress" }) outputs.Add(await places.GetChatAsync(riverstone.Id, thread));

        var json = Timestamp().Replace(JsonSerializer.Serialize(outputs), "\"<time>\"");
        foreach (var n in flatNumbers) Assert.DoesNotContain(n, json, StringComparison.Ordinal);
        Assert.DoesNotContain("UnitNo", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"Flat\"", json, StringComparison.Ordinal);

        // Control: the moderator list does carry them, so the check above can fail.
        var moderatorJson = JsonSerializer.Serialize(await admin.ListUnitsAsync(riverstone.Id));
        Assert.Contains("1203", moderatorJson, StringComparison.Ordinal);
        Assert.Contains("\"Flat\"", moderatorJson, StringComparison.Ordinal);
    }

    [GeneratedRegex("\"\\d{4}-\\d{2}-\\d{2}T[^\"]*\"")]
    private static partial Regex Timestamp();
}
