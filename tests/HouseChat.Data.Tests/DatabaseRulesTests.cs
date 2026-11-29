using HouseChat.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace HouseChat.Data.Tests;

/// <summary>Starts one Postgres container, applies the real migrations, and shares it across tests.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public HouseChatDb NewDb()
    {
        var o = new DbContextOptionsBuilder<HouseChatDb>();
        DataServiceCollectionExtensions.Configure(o, _pg.GetConnectionString());
        return new HouseChatDb(o.Options);
    }

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        await using var db = NewDb();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _pg.DisposeAsync().AsTask();
}

public class DatabaseRulesTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private static int _seq;

    private static string Unique(string s) => $"{s}{Interlocked.Increment(ref _seq)}";

    private static async Task<(Locality locality, Place project, User user)> SeedAsync(HouseChatDb db)
    {
        var slug = Unique("loc");
        var locality = new Locality { Name = slug, City = "Pune", Slug = slug };
        db.Localities.Add(locality);
        var user = new User { FirebaseUid = Unique("uid"), DisplayName = "Anita", Handle = Unique("anita") };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var project = Place.NewProject(Unique("Riverstone Heights "), locality);
        db.Places.Add(project);
        await db.SaveChangesAsync();
        return (locality, project, user);
    }

    private static void AssertUniqueViolation(DbUpdateException ex) =>
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(ex.InnerException).SqlState);

    [Fact]
    public async Task Migrations_create_threads_for_a_project()
    {
        await using var db = fx.NewDb();
        var (_, project, _) = await SeedAsync(db);
        var keys = await db.Threads.Where(t => t.PlaceId == project.Id).OrderBy(t => t.Sort).Select(t => t.Key).ToListAsync();
        Assert.Equal(["general", "progress", "deals", "issues", "reviews"], keys);
    }

    [Fact]
    public async Task Second_post_for_the_same_project_is_rejected()
    {
        await using var db = fx.NewDb();
        var (locality, project, _) = await SeedAsync(db);
        db.Places.Add(Place.NewProject("The " + project.Name.ToUpperInvariant() + " CHS", locality));
        AssertUniqueViolation(await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync()));
    }

    [Fact]
    public async Task Second_post_for_the_same_flat_is_rejected()
    {
        await using var db = fx.NewDb();
        var (_, project, _) = await SeedAsync(db);
        db.Places.Add(Place.NewUnit(project, "C", "1203"));
        await db.SaveChangesAsync();
        db.Places.Add(Place.NewUnit(project, "Wing-C", "Flat C-1203"));
        AssertUniqueViolation(await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync()));
    }

    [Fact]
    public async Task Only_one_review_per_user_per_place()
    {
        await using var db = fx.NewDb();
        var (_, project, user) = await SeedAsync(db);
        var reviews = await db.Threads.SingleAsync(t => t.PlaceId == project.Id && t.Key == "reviews");
        db.Posts.Add(new Post { ThreadId = reviews.Id, PlaceId = project.Id, UserId = user.Id, Kind = PostKind.Review, Rating = 4, Body = "Good so far" });
        db.Posts.Add(new Post { ThreadId = reviews.Id, PlaceId = project.Id, UserId = user.Id, Kind = PostKind.Comment, Body = "Comments are unlimited" });
        await db.SaveChangesAsync();

        db.Posts.Add(new Post { ThreadId = reviews.Id, PlaceId = project.Id, UserId = user.Id, Kind = PostKind.Review, Rating = 1, Body = "Second review" });
        AssertUniqueViolation(await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync()));
    }

    [Fact]
    public async Task Rating_is_only_allowed_on_reviews()
    {
        await using var db = fx.NewDb();
        var (_, project, user) = await SeedAsync(db);
        var general = await db.Threads.SingleAsync(t => t.PlaceId == project.Id && t.Key == "general");
        db.Posts.Add(new Post { ThreadId = general.Id, PlaceId = project.Id, UserId = user.Id, Kind = PostKind.Comment, Rating = 5, Body = "x" });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, Assert.IsType<PostgresException>(ex.InnerException).SqlState);
    }

    [Fact]
    public async Task Fuzzy_name_search_finds_misspellings()
    {
        await using var db = fx.NewDb();
        var (_, project, _) = await SeedAsync(db);
        var hits = await db.Places
            .FromSqlInterpolated($"SELECT * FROM places WHERE similarity(name, {"river stone hights"}) > 0.3")
            .Select(p => p.Id)
            .ToListAsync();
        Assert.Contains(project.Id, hits);
    }
}
