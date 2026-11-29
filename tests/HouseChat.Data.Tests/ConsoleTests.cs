using System.Text.Json;
using HouseChat.Data.Seeding;
using HouseChat.Domain;
using HouseChat.Web.Admin;
using HouseChat.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data.Tests;

/// <summary>The moderator console's rules, against a real database: no duplicate pages, phases, builders, import.</summary>
public class ConsoleTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private static int _seq;
    private static string Unique(string s) => $"{s}{Interlocked.Increment(ref _seq)}";
    private static string Rera() => $"P9{Interlocked.Increment(ref _seq):D10}";

    private static async Task<long> LocalityAsync(HouseChatDb db)
    {
        var name = Unique("Upper Kharadi ");
        Assert.Null(await new AdminService(db).AddLocalityAsync(name, "Pune"));
        return await db.Localities.Where(l => l.Name == name).Select(l => l.Id).SingleAsync();
    }

    [Fact]
    public async Task One_project_holds_all_its_phase_registrations()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var (r1, r2, r3) = (Rera(), Rera(), Rera());
        var result = await admin.SaveProjectAsync(new ProjectForm
        {
            Name = Unique("Planet of Joy "),
            LocalityId = await LocalityAsync(db),
            Status = PlaceStatus.UnderConstruction,
            Registrations = [new() { ReraId = r1, RegisteredName = "Project I" }, new() { ReraId = r2 }, new() { ReraId = r3 }],
            Builders = [new() { Name = "GERA DEVELOPMENTS PRIVATE LIMITED" }, new() { Name = "Gera Developments", Role = "duplicate spelling" }],
            Facts = [new() { Group = FactGroups.Overview, Key = "Towers", Value = "15" }, new() { Key = "", Value = "ignored" }],
        });

        Assert.True(result.Ok, result.Error);
        var page = (await new PlaceService(db).FindAsync(result.Slug!)).Place!;
        Assert.Equal([r1, r2, r3], page.Registrations!.Select(r => r.ReraId));
        Assert.Equal(r1, page.ReraId);
        Assert.True(page.Verified);
        Assert.Single(page.Builders!); // two spellings of one company
        Assert.Equal("15", page.Facts.Single().Facts.Single().Value);

        // Search by any phase's RERA number finds the one page.
        var feed = await new FeedService(db).GetFeedAsync(new Ui.Services.FeedQuery(r3));
        Assert.Equal(result.Slug, Assert.Single(feed.Items).Slug);
    }

    [Fact]
    public async Task A_RERA_number_already_on_another_page_is_refused_with_a_link_to_it()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var locality = await LocalityAsync(db);
        var rera = Rera();
        var first = await admin.SaveProjectAsync(new ProjectForm { Name = Unique("Giardino "), LocalityId = locality, Registrations = [new() { ReraId = rera }] });
        Assert.True(first.Ok);

        var second = await admin.SaveProjectAsync(new ProjectForm { Name = Unique("Something else "), LocalityId = locality, Registrations = [new() { ReraId = rera.ToLowerInvariant() }] });
        Assert.False(second.Ok);
        Assert.Equal(first.Slug, second.ExistingSlug);
    }

    [Fact]
    public async Task Same_name_in_same_locality_is_refused_and_similar_names_are_flagged()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var locality = await LocalityAsync(db);
        var name = Unique("Lodha Estilo ");
        var first = await admin.SaveProjectAsync(new ProjectForm { Name = name, LocalityId = locality }); // no RERA yet
        Assert.True(first.Ok);
        var page = (await new PlaceService(db).FindAsync(first.Slug!)).Place!;
        Assert.Null(page.ReraId);
        Assert.False(page.Verified);

        var again = await admin.SaveProjectAsync(new ProjectForm { Name = "The " + name.ToUpperInvariant(), LocalityId = locality });
        Assert.False(again.Ok);
        Assert.Equal(first.Slug, again.ExistingSlug);

        var similar = await admin.FindSimilarAsync(name.Replace("Estilo", "Estillo", StringComparison.Ordinal), locality, null);
        Assert.Contains(similar, s => s.Slug == first.Slug);
    }

    [Fact]
    public async Task Editing_adds_and_removes_phases_and_links_RERA_later()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var saved = await admin.SaveProjectAsync(new ProjectForm { Name = Unique("Lodha Giardino "), LocalityId = await LocalityAsync(db) });
        var form = (await admin.GetProjectAsync(saved.Id!.Value))!;
        var (a, b) = (Rera(), Rera());
        form.Registrations = [new() { ReraId = a }, new() { ReraId = b }];
        Assert.True((await admin.SaveProjectAsync(form)).Ok);

        form = (await admin.GetProjectAsync(saved.Id.Value))!;
        Assert.Equal([a, b], form.Registrations.Select(r => r.ReraId));
        form.Registrations.RemoveAt(0);
        Assert.True((await admin.SaveProjectAsync(form)).Ok);

        await using var fresh = fx.NewDb();
        var place = await fresh.Places.Include(p => p.Registrations).SingleAsync(p => p.Id == saved.Id);
        Assert.Equal([b], place.Registrations.Select(r => r.ReraId));
        Assert.Equal(b, place.ReraId);
    }

    [Fact]
    public async Task Featured_order_is_exactly_the_list_given()
    {
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var locality = await LocalityAsync(db);
        var ids = new List<long>();
        for (var i = 0; i < 3; i++)
            ids.Add((await admin.SaveProjectAsync(new ProjectForm { Name = Unique("Featured "), LocalityId = locality })).Id!.Value);

        await admin.SetFeaturedAsync([ids[2], ids[0]]);
        Assert.Equal([ids[2], ids[0]], (await admin.ListFeaturedAsync()).Where(r => ids.Contains(r.Id)).Select(r => r.Id));
        await admin.SetFeaturedAsync([ids[0]]);
        Assert.Equal([ids[0]], (await admin.ListFeaturedAsync()).Where(r => ids.Contains(r.Id)).Select(r => r.Id));
    }

    [Fact]
    public async Task Import_creates_projects_with_phases_and_is_safe_to_repeat()
    {
        var (r1, r2) = (Rera(), Rera());
        var slug = Unique("importville");
        var json = $$"""
            {
              "localities": [ { "slug": "{{slug}}", "name": "{{slug}}", "city": "Pune" } ],
              "projects": [ {
                "key": "poj", "name": "{{Unique("Imported Joy ")}}", "locality": "{{slug}}", "rera": "{{r1}}",
                "builder": "Gera Developments Private Limited", "source": "Rera", "sourceUrl": "https://example.org/1",
                "registrations": [ { "rera": "{{r2}}", "name": "Project II" } ],
                "facts": { "Legal": { "Registered name": "IMPORTED JOY PROJECT I", "Pincode": "412207" } }
              } ]
            }
            """;
        var file = JsonSerializer.Deserialize<SeedFile>(json, Seeder.Json)!;
        await using var db = fx.NewDb();
        var admin = new AdminService(db);
        var first = await admin.ImportAsync(file);
        Assert.Equal(1, first.Places);
        Assert.Equal(new SeedResult(0, 0, 0), await admin.ImportAsync(file));

        var regs = await db.ProjectRegistrations.Where(r => r.ReraId == r1 || r.ReraId == r2).OrderBy(r => r.Sort).ToListAsync();
        Assert.Equal([r1, r2], regs.Select(r => r.ReraId));
        Assert.Equal("IMPORTED JOY PROJECT I", regs[0].RegisteredName); // the registry's exact wording
        Assert.Equal("https://example.org/1", regs[0].SourceUrl);
    }

    [Fact]
    public void Photo_metadata_is_removed_before_saving()
    {
        // SOI, APP0 (JFIF), APP1 (EXIF with "GPS"), COM, SOS + data, EOI
        byte[] jpeg =
        [
            0xFF, 0xD8,
            0xFF, 0xE0, 0x00, 0x07, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00,
            0xFF, 0xE1, 0x00, 0x08, (byte)'E', (byte)'x', (byte)'i', (byte)'f', (byte)'G', (byte)'P',
            0xFF, 0xFE, 0x00, 0x05, (byte)'h', (byte)'i', (byte)'!',
            0xFF, 0xDA, 0x00, 0x04, 0x01, 0x02, 0x11, 0x22, 0x33,
            0xFF, 0xD9,
        ];
        var clean = MediaStore.StripJpeg(jpeg);
        Assert.DoesNotContain((byte)'G', clean.Skip(2).Take(20));
        Assert.Equal([0xFF, 0xD8, 0xFF, 0xE0], clean.Take(4));
        Assert.Equal(jpeg.Length - 10 - 7, clean.Length);
        Assert.Equal([0xFF, 0xD9], clean[^2..]);
    }

    [Fact]
    public void RERA_lookup_reads_the_public_search_card()
    {
        const string html = """
            <div><h4># P52100031809</h4><p>Geras Planet of Joy Project II</p><p>Gera Developments Private Limited</p>
            <span>Haveli Find Route</span><div>Pincode</div><div>412207</div>
            <a href="https://maharerait.maharashtra.gov.in/public/project/view/12345">View Details</a></div>
            <div><h4># P52100031875</h4><p>Other</p></div>
            """;
        var listing = ReraLookup.Parse(html, "P52100031809")!;
        Assert.Equal("Geras Planet of Joy Project II", listing.Name);
        Assert.Equal("Gera Developments Private Limited", listing.Promoter);
        Assert.Equal("412207", listing.Pincode);
        Assert.Equal("https://maharerait.maharashtra.gov.in/public/project/view/12345", listing.DetailsUrl);
        Assert.Null(ReraLookup.Parse(html, "P52100099999"));
        Assert.Equal("Goel Ganga India Pvt Ltd", Names.Nice("GOEL GANGA INDIA PVT LTD"));
        Assert.Equal("Mind Space Shelters LLP", Names.Nice("MIND SPACE SHELTERS LLP"));
    }
}
