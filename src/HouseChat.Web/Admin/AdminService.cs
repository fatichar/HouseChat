using HouseChat.Data;
using HouseChat.Data.Seeding;
using HouseChat.Domain;
using HouseChat.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Admin;

// ---------- Forms and rows the console works with ----------

public sealed class ProjectForm
{
    public long? Id { get; set; }
    public string Name { get; set; } = "";
    public long LocalityId { get; set; }
    public PlaceStatus? Status { get; set; }
    public DateOnly? Possession { get; set; }
    public string? Config { get; set; }
    public List<RegistrationForm> Registrations { get; set; } = [];
    public List<BuilderForm> Builders { get; set; } = [];
    public List<FactForm> Facts { get; set; } = [];
}

public sealed class RegistrationForm
{
    public string ReraId { get; set; } = "";
    public string? RegisteredName { get; set; }
    public string? Promoter { get; set; }
    public string? Pincode { get; set; }
    public string? SourceUrl { get; set; }
}

public sealed class BuilderForm
{
    public string Name { get; set; } = "";
    public string? Role { get; set; }
}

public sealed class FactForm
{
    public string Group { get; set; } = FactGroups.Overview;
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    /// <summary>Rera when copied from MahaRERA (with its link); User for anything else (brochure, site visit).</summary>
    public PlaceSource Source { get; set; } = PlaceSource.User;
    public string? SourceUrl { get; set; }
}

public sealed record PlaceRow(long Id, string Slug, string Name, string Locality, int Registrations, string? Builders, int? Featured, int Photos, int Posts);

public sealed record LocalityRow(long Id, string Name, string City, string Slug, int Projects);

public sealed record BuilderRow(long Id, string Name, string Slug, int Projects);

public sealed record PhotoRow(long Id, string Url, string Caption, int Sort);

public sealed record SimilarPlace(long Id, string Slug, string Name, string Locality, double Score);

/// <summary>Outcome of a save: the project, or what stopped it (a duplicate points at the existing page).</summary>
public sealed record SaveResult(long? Id, string? Slug, string? Error, string? ExistingSlug = null)
{
    public bool Ok => Error is null;
}

/// <summary>
/// Everything the moderator console does to the database. Places are created through the same domain
/// factories and unique keys as everywhere else, so the console can't create a second page for a place.
/// </summary>
public sealed class AdminService(HouseChatDb db)
{
    public async Task<List<PlaceRow>> ListPlacesAsync(string? search, long? localityId, CancellationToken ct = default)
    {
        var q = db.Places.AsNoTracking().Where(p => p.Kind == PlaceKind.Project && p.MergedIntoId == null);
        if (localityId is not null) q = q.Where(p => p.LocalityId == localityId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            var rera = Normalize.Rera(s);
            q = q.Where(p => EF.Functions.ILike(p.Name, $"%{s}%") || (rera.Length >= 6 && p.Registrations.Any(r => r.ReraId == rera)));
        }
        var rows = await q.OrderBy(p => p.Name).Take(300).Select(p => new
        {
            p.Id, p.PublicSlug, p.Name, Locality = p.Locality!.Name, Regs = p.Registrations.Count, p.FeaturedRank,
            Photos = p.Photos.Count,
            Posts = db.Posts.Count(x => x.PlaceId == p.Id && x.DeletedAt == null),
            Builders = p.Builders.OrderBy(b => b.Sort).Select(b => b.Builder!.Name).ToList(),
        }).ToListAsync(ct);
        return rows.Select(r => new PlaceRow(r.Id, r.PublicSlug, r.Name, r.Locality, r.Regs,
            r.Builders.Count == 0 ? null : string.Join(", ", r.Builders), r.FeaturedRank, r.Photos, r.Posts)).ToList();
    }

    public async Task<ProjectForm?> GetProjectAsync(long id, CancellationToken ct = default)
    {
        var p = await db.Places.AsNoTracking()
            .Include(x => x.Registrations).Include(x => x.Builders).ThenInclude(b => b.Builder).Include(x => x.Facts)
            .AsSplitQuery()
            .SingleOrDefaultAsync(x => x.Id == id && x.Kind == PlaceKind.Project, ct);
        if (p is null) return null;
        return new ProjectForm
        {
            Id = p.Id, Name = p.Name, LocalityId = p.LocalityId, Status = p.Status, Possession = p.PossessionDate, Config = p.Config,
            Registrations = p.Registrations.OrderBy(r => r.Sort).Select(r => new RegistrationForm
            {
                ReraId = r.ReraId, RegisteredName = r.RegisteredName, Promoter = r.Promoter, Pincode = r.Pincode, SourceUrl = r.SourceUrl,
            }).ToList(),
            Builders = p.Builders.OrderBy(b => b.Sort).Select(b => new BuilderForm { Name = b.Builder!.Name, Role = b.Role }).ToList(),
            Facts = p.Facts.OrderBy(f => FactGroups.Rank(f.Group)).ThenBy(f => f.Id).Select(f => new FactForm
            {
                Group = f.Group, Key = f.Key, Value = f.Value, Source = f.Source, SourceUrl = f.SourceUrl,
            }).ToList(),
        };
    }

    /// <summary>Existing projects with a similar name in the same locality: the "did you mean" check before creating.</summary>
    public async Task<List<SimilarPlace>> FindSimilarAsync(string name, long localityId, long? exceptId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 3) return [];
        var n = name.Trim();
        return await db.Places.AsNoTracking()
            .Where(p => p.Kind == PlaceKind.Project && p.MergedIntoId == null && p.Id != exceptId
                        && p.LocalityId == localityId && HouseChatDb.Similarity(p.Name, n) > 0.4)
            .OrderByDescending(p => HouseChatDb.Similarity(p.Name, n))
            .Take(3)
            .Select(p => new SimilarPlace(p.Id, p.PublicSlug, p.Name, p.Locality!.Name, HouseChatDb.Similarity(p.Name, n)))
            .ToListAsync(ct);
    }

    public async Task<SaveResult> SaveProjectAsync(ProjectForm form, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var name = form.Name.Trim();
        if (name.Length == 0) return new SaveResult(null, null, "Give the project a name.");
        var locality = await db.Localities.SingleOrDefaultAsync(l => l.Id == form.LocalityId, ct);
        if (locality is null) return new SaveResult(null, null, "Pick a locality.");

        var regs = form.Registrations.Where(r => !string.IsNullOrWhiteSpace(r.ReraId)).ToList();
        var reraIds = regs.Select(r => Normalize.Rera(r.ReraId)).ToList();
        if (reraIds.Any(r => r.Length < 6)) return new SaveResult(null, null, "One of the RERA numbers doesn't look right.");
        if (reraIds.Distinct().Count() != reraIds.Count) return new SaveResult(null, null, "The same RERA number is listed twice.");

        // A RERA number belongs to one project: if it's already on another page, send the moderator there.
        var taken = await db.ProjectRegistrations.AsNoTracking()
            .Where(r => reraIds.Contains(r.ReraId) && r.PlaceId != (form.Id ?? 0))
            .Select(r => new { r.ReraId, Slug = db.Places.Where(p => p.Id == r.PlaceId).Select(p => p.PublicSlug).FirstOrDefault() })
            .FirstOrDefaultAsync(ct);
        if (taken is not null)
            return new SaveResult(null, null, $"RERA {taken.ReraId} already belongs to another project.", taken.Slug);

        Place place;
        if (form.Id is { } id)
        {
            place = await db.Places.Include(p => p.Registrations).Include(p => p.Builders).Include(p => p.Facts)
                .AsSplitQuery().SingleAsync(p => p.Id == id, ct);
            place.Name = name;
            place.LocalityId = locality.Id;
        }
        else
        {
            var source = reraIds.Count > 0 ? PlaceSource.Rera : PlaceSource.User;
            place = Place.NewProject(name, locality, reraIds.FirstOrDefault(), source: source);
            if (await db.Places.AnyAsync(p => p.CanonicalKey == place.CanonicalKey, ct))
            {
                var existing = await db.Places.Where(p => p.CanonicalKey == place.CanonicalKey).Select(p => p.PublicSlug).FirstAsync(ct);
                return new SaveResult(null, null, "This project already has a page.", existing);
            }
            var slug = place.PublicSlug;
            for (var n = 2; await db.Places.AnyAsync(p => p.PublicSlug == place.PublicSlug, ct); n++) place.PublicSlug = $"{slug}-{n}";
            db.Places.Add(place);
        }

        place.Status = form.Status;
        place.PossessionDate = form.Possession;
        place.Config = string.IsNullOrWhiteSpace(form.Config) ? null : form.Config.Trim();

        // Registrations: keep the ones still listed (updating their details), add new ones, drop removed ones.
        place.Registrations.RemoveAll(r => !reraIds.Contains(r.ReraId));
        foreach (var (r, rera) in regs.Zip(reraIds))
        {
            var existing = place.Registrations.FirstOrDefault(x => x.ReraId == rera)
                           ?? place.AddRegistration(rera);
            existing.RegisteredName = Blank(r.RegisteredName);
            existing.Promoter = Blank(r.Promoter);
            existing.Pincode = Blank(r.Pincode);
            existing.SourceUrl = Blank(r.SourceUrl);
            existing.Sort = reraIds.IndexOf(rera);
        }
        place.ReraId = reraIds.FirstOrDefault();
        place.Verified = reraIds.Count > 0;

        // Builders, lead first: find or create each by its canonical key.
        place.Builders.Clear();
        var seen = new HashSet<string>();
        foreach (var (b, i) in form.Builders.Where(b => !string.IsNullOrWhiteSpace(b.Name)).Select((b, i) => (b, i)))
        {
            var key = CanonicalKeys.Builder(b.Name);
            if (!seen.Add(key)) continue;
            var builder = db.Builders.Local.FirstOrDefault(x => x.CanonicalKey == key)
                          ?? await db.Builders.FirstOrDefaultAsync(x => x.CanonicalKey == key, ct)
                          ?? db.Builders.Add(Builder.New(b.Name)).Entity;
            place.Builders.Add(new ProjectBuilder { Builder = builder, Sort = i, Role = Blank(b.Role) });
        }

        // Facts: replace with what the form holds.
        place.Facts.Clear();
        foreach (var f in form.Facts.Where(f => !string.IsNullOrWhiteSpace(f.Key) && !string.IsNullOrWhiteSpace(f.Value)))
        {
            if (place.Facts.Any(x => x.Group == f.Group && x.Key == f.Key.Trim() && x.Source == f.Source)) continue;
            place.Facts.Add(new PlaceFact
            {
                Group = f.Group, Key = f.Key.Trim(), Value = f.Value.Trim(), Source = f.Source,
                SourceUrl = Blank(f.SourceUrl), AsOf = DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync(ct);
        return new SaveResult(place.Id, place.PublicSlug, null);
    }

    // ---------- Localities ----------

    public async Task<List<LocalityRow>> ListLocalitiesAsync(CancellationToken ct = default) =>
        await db.Localities.AsNoTracking().OrderBy(l => l.City).ThenBy(l => l.Name)
            .Select(l => new LocalityRow(l.Id, l.Name, l.City, l.Slug,
                db.Places.Count(p => p.LocalityId == l.Id && p.Kind == PlaceKind.Project && p.MergedIntoId == null)))
            .ToListAsync(ct);

    public async Task<string?> AddLocalityAsync(string name, string city, CancellationToken ct = default)
    {
        name = name.Trim();
        city = city.Trim();
        if (name.Length == 0 || city.Length == 0) return "Give the locality a name and a city.";
        var slug = Slugs.From(name);
        if (await db.Localities.AnyAsync(l => l.Slug == slug, ct)) return $"{name} already exists.";
        db.Localities.Add(new Locality { Name = name, City = city, Slug = slug });
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ---------- Builders ----------

    public async Task<List<BuilderRow>> ListBuildersAsync(CancellationToken ct = default) =>
        await db.Builders.AsNoTracking().Where(b => b.MergedIntoId == null).OrderBy(b => b.Name)
            .Select(b => new BuilderRow(b.Id, b.Name, b.Slug, db.ProjectBuilders.Count(x => x.BuilderId == b.Id)))
            .ToListAsync(ct);

    public async Task<List<string>> SuggestBuildersAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2) return [];
        var t = text.Trim();
        return await db.Builders.AsNoTracking()
            .Where(b => b.MergedIntoId == null && (EF.Functions.ILike(b.Name, $"%{t}%") || HouseChatDb.Similarity(b.Name, t) > 0.3))
            .OrderByDescending(b => HouseChatDb.Similarity(b.Name, t)).Take(6).Select(b => b.Name).ToListAsync(ct);
    }

    /// <summary>Renames a builder (its key follows), unless the new name is another builder's.</summary>
    public async Task<string?> RenameBuilderAsync(long id, string name, CancellationToken ct = default)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give the builder a name.";
        var key = CanonicalKeys.Builder(name);
        if (await db.Builders.AnyAsync(b => b.CanonicalKey == key && b.Id != id, ct)) return "Another builder already has that name.";
        var builder = await db.Builders.SingleAsync(b => b.Id == id, ct);
        builder.Name = name;
        builder.CanonicalKey = key;
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ---------- Featured ----------

    public async Task<List<PlaceRow>> ListFeaturedAsync(CancellationToken ct = default) =>
        (await ListAllFeaturedAsync(ct)).OrderBy(r => r.Featured).ToList();

    private async Task<List<PlaceRow>> ListAllFeaturedAsync(CancellationToken ct) =>
        await db.Places.AsNoTracking().Where(p => p.FeaturedRank != null && p.MergedIntoId == null)
            .Select(p => new PlaceRow(p.Id, p.PublicSlug, p.Kind == PlaceKind.Property ? p.Name : p.Name, p.Locality!.Name,
                p.Registrations.Count, null, p.FeaturedRank, p.Photos.Count, 0))
            .ToListAsync(ct);

    /// <summary>Sets the featured order to exactly this list of place ids (first = first slide).</summary>
    public async Task SetFeaturedAsync(IReadOnlyList<long> placeIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(placeIds);
        var current = await db.Places.Where(p => p.FeaturedRank != null || placeIds.Contains(p.Id)).ToListAsync(ct);
        foreach (var p in current)
        {
            var i = placeIds.ToList().IndexOf(p.Id);
            p.FeaturedRank = i < 0 ? null : i + 1;
        }
        await db.SaveChangesAsync(ct);
    }

    // ---------- Photos ----------

    public async Task<List<PhotoRow>> ListPhotosAsync(long placeId, CancellationToken ct = default) =>
        await db.PlacePhotos.AsNoTracking().Where(x => x.PlaceId == placeId).OrderBy(x => x.Sort).ThenBy(x => x.Id)
            .Select(x => new PhotoRow(x.Id, x.Url, x.Caption, x.Sort)).ToListAsync(ct);

    /// <summary>The project registered under a RERA number (any of its phases), or null.</summary>
    public async Task<long?> ProjectIdForReraAsync(string reraId, CancellationToken ct = default)
    {
        var rera = Normalize.Rera(reraId);
        var placeId = await db.Places.AsNoTracking().Where(x => x.Kind == PlaceKind.Project && x.MergedIntoId == null && x.ReraId == rera).Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);
        if (placeId is not null) return placeId;
        return await db.ProjectRegistrations.AsNoTracking().Where(x => x.ReraId == rera).Select(x => (long?)x.PlaceId).FirstOrDefaultAsync(ct);
    }

    public async Task AddPhotoAsync(long placeId, string url, string caption, long? addedBy, CancellationToken ct = default)
    {
        var sort = await db.PlacePhotos.Where(x => x.PlaceId == placeId).Select(x => (int?)x.Sort).MaxAsync(ct) ?? -1;
        db.PlacePhotos.Add(new PlacePhoto { PlaceId = placeId, Url = url, Caption = caption.Trim(), Sort = sort + 1, Source = PlaceSource.User, AddedById = addedBy });
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdatePhotoAsync(long photoId, string caption, int? move, CancellationToken ct = default)
    {
        var photo = await db.PlacePhotos.SingleAsync(x => x.Id == photoId, ct);
        photo.Caption = caption.Trim();
        if (move is { } delta)
        {
            var siblings = await db.PlacePhotos.Where(x => x.PlaceId == photo.PlaceId).OrderBy(x => x.Sort).ThenBy(x => x.Id).ToListAsync(ct);
            var i = siblings.IndexOf(photo);
            var j = Math.Clamp(i + delta, 0, siblings.Count - 1);
            siblings.RemoveAt(i);
            siblings.Insert(j, photo);
            for (var k = 0; k < siblings.Count; k++) siblings[k].Sort = k;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task DeletePhotoAsync(long photoId, CancellationToken ct = default)
    {
        await db.PlacePhotos.Where(x => x.Id == photoId).ExecuteDeleteAsync(ct);
    }

    // ---------- Import ----------

    /// <summary>Applies a seed-format JSON file (localities, projects, facts, phases). Existing rows are left alone.</summary>
    public async Task<SeedResult> ImportAsync(SeedFile file, CancellationToken ct = default) =>
        await Seeder.ApplyAsync(db, file, DateTimeOffset.UtcNow, ct);

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
