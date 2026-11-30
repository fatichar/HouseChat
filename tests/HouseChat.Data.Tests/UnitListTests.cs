using System.Text.Json;
using HouseChat.Data.Seeding;
using HouseChat.Domain;
using HouseChat.Domain.Identity;
using HouseChat.Ui.Services;
using HouseChat.Web.Admin;
using HouseChat.Web.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HouseChat.Data.Tests;

/// <summary>Project unit lists (generator, import, uniqueness) and the privacy of unpublished home pages.</summary>
public class UnitListTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private static int _seq;
    private static string Unique(string s) => $"{s}{Interlocked.Increment(ref _seq)}";

    private static async Task<(long Id, string Slug, string LocalitySlug)> NewProjectAsync(HouseChatDb db, string? builder = null)
    {
        var admin = new AdminService(db);
        var loc = Unique("unitville");
        Assert.Null(await admin.AddLocalityAsync(loc, "Pune"));
        var localityId = await db.Localities.Where(l => l.Slug == loc).Select(l => l.Id).SingleAsync();
        var saved = await admin.SaveProjectAsync(new ProjectForm
        {
            Name = Unique("Unit Heights "), LocalityId = localityId,
            Builders = builder is null ? [] : [new() { Name = builder }],
        });
        Assert.True(saved.Ok, saved.Error);
        return (saved.Id!.Value, saved.Slug!, loc);
    }

    [Fact]
    public async Task Generator_makes_flats_floor_by_floor_with_the_default_pattern()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var (project, _, _) = await NewProjectAsync(db);

        var result = await admin.GenerateUnitsAsync(project, new UnitGeneratorForm { Tower = "C", FloorFrom = 11, FloorTo = 12, FlatsPerFloor = 4, Config = "3 BHK" });
        Assert.Equal(new UnitsResult(8, 0), result);

        var tower = Assert.Single(await admin.ListUnitsAsync(project));
        Assert.Equal("C", tower.Tower);
        Assert.Equal(["1101", "1102", "1103", "1104", "1201", "1202", "1203", "1204"], tower.Units.Select(u => u.Flat));
        Assert.Equal([11, 11, 11, 11, 12, 12, 12, 12], tower.Units.Select(u => u.Floor!.Value));
        Assert.All(tower.Units, u => Assert.Equal("3 BHK", u.Config));
    }

    [Fact]
    public async Task Generator_supports_custom_patterns_and_ground_floor()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var (project, _, _) = await NewProjectAsync(db);
        var form = new UnitGeneratorForm { Tower = "B", FloorFrom = 0, FloorTo = 1, FlatsPerFloor = 2, Pattern = "B-{floor}{nn}" };
        Assert.Equal(["B-001", "B-002", "B-101", "B-102"], form.ToGenerator().Generate().Select(u => u.Flat));
        Assert.True((await admin.GenerateUnitsAsync(project, form)).Ok);
        Assert.Equal(4, (await admin.ListUnitsAsync(project)).Single().Units.Count);
    }

    [Fact]
    public async Task Generator_is_idempotent_and_reports_added_and_skipped()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var (project, _, _) = await NewProjectAsync(db);
        var form = new UnitGeneratorForm { Tower = "Tower A", FloorFrom = 1, FloorTo = 5, FlatsPerFloor = 4 };

        Assert.Equal(new UnitsResult(20, 0), await admin.GenerateUnitsAsync(project, form));
        Assert.Equal(new UnitsResult(0, 20), await admin.GenerateUnitsAsync(project, form));

        // Growing the tower adds only the new floor; "Wing A" is the same tower as "Tower A".
        form.Tower = "Wing A";
        form.FloorTo = 6;
        Assert.Equal(new UnitsResult(4, 20), await admin.GenerateUnitsAsync(project, form));
        Assert.Equal(24, await db.ProjectUnits.CountAsync(u => u.ProjectId == project));
    }

    [Theory]
    [InlineData(5, 3, 4, "{floor}{nn}")]    // floors backwards
    [InlineData(1, 5, 0, "{floor}{nn}")]    // no flats
    [InlineData(1, 5, 100, "{floor}{nn}")]  // too many per floor for {nn}
    [InlineData(1, 5, 4, "{floor}")]        // every flat on a floor would collide
    [InlineData(0, 200, 99, "{floor}{nn}")] // far too many in one go
    public async Task Generator_refuses_nonsense_without_touching_the_list(int from, int to, int perFloor, string pattern)
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var (project, _, _) = await NewProjectAsync(db);
        var result = await admin.GenerateUnitsAsync(project, new UnitGeneratorForm { Tower = "A", FloorFrom = from, FloorTo = to, FlatsPerFloor = perFloor, Pattern = pattern });
        Assert.False(result.Ok);
        Assert.Empty(await admin.ListUnitsAsync(project));
    }

    [Fact]
    public async Task Canonical_key_is_unique_for_a_unit_in_the_database()
    {
        await using var db = fx.NewDb();
        var (project, _, _) = await NewProjectAsync(db);
        db.ProjectUnits.Add(ProjectUnit.New(project, "C", "1203"));
        await db.SaveChangesAsync();

        Assert.Equal($"unit:{project}:c:1203", await db.ProjectUnits.Where(u => u.ProjectId == project).Select(u => u.CanonicalKey).SingleAsync());

        // "Tower C" / "C-1203" is the same flat.
        await using var other = fx.NewDb();
        other.ProjectUnits.Add(ProjectUnit.New(project, "Tower C", "C-1203"));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(ex.InnerException).SqlState);

        // The same flat number in another project or another tower is a different flat.
        var (second, _, _) = await NewProjectAsync(db);
        db.ProjectUnits.AddRange(ProjectUnit.New(second, "C", "1203"), ProjectUnit.New(project, "D", "1203"));
        await db.SaveChangesAsync();
    }

    [Fact]
    public void Unit_without_a_tower_guesses_its_floor_and_a_blank_flat_is_refused()
    {
        var u = ProjectUnit.New(1, null, "0704");
        Assert.Null(u.Tower);
        Assert.Equal(7, u.Floor);
        Assert.Equal("unit:1::0704", u.CanonicalKey);
        Assert.Throws<ArgumentException>(() => ProjectUnit.New(1, "A", "  "));
    }

    [Fact]
    public async Task Import_lists_flats_and_generated_towers_and_is_safe_to_repeat()
    {
        var slug = Unique("unitimport");
        var name = Unique("Imported Units ");
        var json = $$"""
            {
              "localities": [ { "slug": "{{slug}}", "name": "{{slug}}", "city": "Pune" } ],
              "projects": [ {
                "key": "p", "name": "{{name}}", "locality": "{{slug}}",
                "unitList": [
                  { "tower": "A", "flat": "101", "config": "2 BHK" },
                  { "tower": "A", "flat": "A-101" },
                  { "tower": "B", "flat": "PH-1", "floor": 9 }
                ],
                "unitGenerators": [ { "tower": "C", "floorFrom": 1, "floorTo": 2, "flatsPerFloor": 2 } ]
              } ]
            }
            """;
        var file = JsonSerializer.Deserialize<SeedFile>(json, Seeder.Json)!;
        await using var db = fx.NewDb();
        var admin = new AdminService(db);

        var first = await admin.ImportAsync(file);
        Assert.Equal(1, first.Places);
        Assert.Equal(2 + 4, first.Units); // "A-101" repeats "101" in tower A
        Assert.Equal(0, (await admin.ImportAsync(file)).Units);

        var projectId = await db.Places.Where(p => p.Name == name).Select(p => p.Id).SingleAsync();
        var towers = await admin.ListUnitsAsync(projectId);
        Assert.Equal(["A", "B", "C"], towers.Select(t => t.Tower));
        Assert.Equal("2 BHK", towers[0].Units.Single().Config);
        Assert.Equal(1, towers[0].Units.Single().Floor); // guessed from 101
        Assert.Equal(9, towers[1].Units.Single().Floor);
        Assert.Equal(["101", "102", "201", "202"], towers[2].Units.Select(u => u.Flat));
    }

    [Fact]
    public async Task Import_refuses_a_flat_with_no_identifying_characters()
    {
        var slug = Unique("unitbad");
        var file = JsonSerializer.Deserialize<SeedFile>($$"""
            { "localities": [ { "slug": "{{slug}}", "name": "{{slug}}", "city": "Pune" } ],
              "projects": [ { "key": "p", "name": "{{Unique("Bad Units ")}}", "locality": "{{slug}}", "unitList": [ { "tower": "A", "flat": "--" } ] } ] }
            """, Seeder.Json)!;
        await using var db = fx.NewDb();
        await Assert.ThrowsAsync<InvalidDataException>(() => new AdminService(db).ImportAsync(file));
    }

    [Fact]
    public async Task A_flat_with_claims_cannot_be_deleted_but_others_can()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var (project, _, _) = await NewProjectAsync(db);
        Assert.True((await admin.GenerateUnitsAsync(project, new UnitGeneratorForm { Tower = "A", FloorFrom = 1, FloorTo = 1, FlatsPerFloor = 2 })).Ok);
        var units = (await admin.ListUnitsAsync(project)).Single().Units;
        var user = new User { FirebaseUid = Unique("uid"), DisplayName = "Anita", Handle = Unique("anita") };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.UnitClaims.Add(new UnitClaim { UnitId = units[0].Id, UserId = user.Id });
        await db.SaveChangesAsync();

        Assert.NotNull(await admin.DeleteUnitAsync(units[0].Id));
        Assert.Null(await admin.DeleteUnitAsync(units[1].Id));
        var left = (await admin.ListUnitsAsync(project)).Single().Units;
        Assert.Equal(units[0].Id, Assert.Single(left).Id);
        Assert.Equal(1, left[0].Claims);
    }

    // ---------- Unpublished home pages ----------

    private sealed record Setup(Place Project, string LocalitySlug, Place Flat, string Builder, User Claimant);

    /// <summary>A project with a builder and a post, plus one private (unpublished) flat page with a post, a member and a claimant.</summary>
    private static async Task<Setup> PrivateFlatAsync(HouseChatDb db)
    {
        var builder = Unique("Hidden Builders ");
        var (projectId, _, localitySlug) = await NewProjectAsync(db, builder);
        var project = await db.Places.Include(p => p.Threads).SingleAsync(p => p.Id == projectId);
        project.Status = PlaceStatus.UnderConstruction;
        var claimant = new User { FirebaseUid = Unique("uid"), DisplayName = "Priya", Handle = Unique("priya") };
        db.Users.Add(claimant);
        await db.SaveChangesAsync();
        db.Posts.Add(new Post { PlaceId = project.Id, ThreadId = project.Threads[0].Id, UserId = claimant.Id, Body = "Project chatter" });

        var flat = Place.NewUnit(project, "C", "1203", config: "3 BHK");
        flat.IsPublished = false;
        db.Places.Add(flat);
        await db.SaveChangesAsync();
        db.Posts.Add(new Post { PlaceId = flat.Id, ThreadId = flat.Threads[0].Id, UserId = claimant.Id, Body = "Secret flat chatter" });
        db.Memberships.Add(new Membership { PlaceId = flat.Id, UserId = claimant.Id, Role = MembershipRole.Buyer });
        var unit = ProjectUnit.New(project.Id, "C", "1203", config: "3 BHK");
        unit.HomePlaceId = flat.Id;
        db.ProjectUnits.Add(unit);
        await db.SaveChangesAsync();
        db.UnitClaims.Add(new UnitClaim { UnitId = unit.Id, UserId = claimant.Id });
        await db.SaveChangesAsync();
        return new Setup(project, localitySlug, flat, builder, claimant);
    }

    [Fact]
    public async Task Unpublished_flat_is_not_found_and_absent_from_every_listing()
    {
        await using var db = fx.NewDb();
        var s = await PrivateFlatAsync(db);
        var places = new PlaceService(db);
        var feeds = new FeedService(db);

        Assert.Same(PlaceLookup.Missing, await places.FindAsync(s.Flat.PublicSlug));
        Assert.Empty(await places.GetPostsAsync(s.Flat.Id));
        Assert.Empty(await places.GetChatAsync(s.Flat.Id, "main"));
        Assert.Empty((await places.GetPeopleAsync(s.Flat.Id)).Roles);

        // The project page, its Units tab and its unit count.
        var project = (await places.FindAsync(s.Project.PublicSlug)).Place!;
        Assert.Equal(0, project.UnitCount);
        Assert.Empty(await places.GetUnitsAsync(s.Project.Id));
        Assert.Single(await places.GetPostsAsync(s.Project.Id)); // the project's own chatter is still there

        // Feed (homes, search) and the locality counts.
        var homes = await feeds.GetFeedAsync(new FeedQuery(Kind: FeedKind.Homes, Locality: s.LocalitySlug));
        Assert.Empty(homes.Items);
        Assert.Empty(homes.Localities);
        var search = await feeds.GetFeedAsync(new FeedQuery("Tower C", FeedKind.Homes));
        Assert.DoesNotContain(search.Items, c => c.Slug == s.Flat.PublicSlug);
        var projects = await feeds.GetFeedAsync(new FeedQuery(Locality: s.LocalitySlug));
        Assert.Equal(s.Project.PublicSlug, Assert.Single(projects.Items).Slug);

        // The builder page counts the project's posts, not the private flat's.
        var builder = (await new BuilderService(db).FindAsync(Slugs.From(s.Builder))).Builder!;
        Assert.Equal(1, builder.Projects.Single().PostCount);
        Assert.Equal(1, builder.PostCount);

        // Featuring a private page does not put it in the carousel.
        var row = await db.Places.SingleAsync(p => p.Id == s.Flat.Id);
        row.FeaturedRank = 1;
        await db.SaveChangesAsync();
        Assert.DoesNotContain(await feeds.GetFeaturedAsync(), f => f.Slug == s.Flat.PublicSlug);
    }

    [Fact]
    public async Task Publishing_makes_the_flat_visible_and_a_claimant_sees_it_through_the_hook()
    {
        await using var db = fx.NewDb();
        var s = await PrivateFlatAsync(db);

        Assert.DoesNotContain(await db.Places.VisibleTo(db, null).Select(p => p.Id).ToListAsync(), id => id == s.Flat.Id);
        Assert.DoesNotContain(await db.Places.VisibleTo(db, s.Claimant.Id + 99_999).Select(p => p.Id).ToListAsync(), id => id == s.Flat.Id);
        Assert.Contains(await db.Places.VisibleTo(db, s.Claimant.Id).Select(p => p.Id).ToListAsync(), id => id == s.Flat.Id);
        Assert.Contains(await db.Places.VisibleTo(db, null).Select(p => p.Id).ToListAsync(), id => id == s.Project.Id);

        var flat = await db.Places.SingleAsync(p => p.Id == s.Flat.Id);
        flat.IsPublished = true;
        flat.PublishedById = s.Claimant.Id;
        flat.PublishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var places = new PlaceService(db);
        Assert.NotNull((await places.FindAsync(s.Flat.PublicSlug)).Place);
        Assert.Single(await places.GetUnitsAsync(s.Project.Id));
        Assert.Equal(1, (await places.FindAsync(s.Project.PublicSlug)).Place!.UnitCount);
    }

    [Fact]
    public async Task Rows_that_predate_the_column_stay_public()
    {
        await using var db = fx.NewDb();
        var (project, _, _) = await NewProjectAsync(db);
        Assert.True(await db.Places.Where(p => p.Id == project).Select(p => p.IsPublished).SingleAsync());
        // The column default is true at the database level too, as for rows that existed before the migration.
        var key = Unique("proj:raw:default");
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO places (kind, canonical_key, public_slug, name, locality_id, source, verified, created_at) " +
            "SELECT 'Project', {0}, {0}, 'Raw default', locality_id, 'User', false, now() FROM places WHERE id = {1}", key, project);
        Assert.True(await db.Places.Where(p => p.PublicSlug == key).Select(p => p.IsPublished).SingleAsync());
    }
}
