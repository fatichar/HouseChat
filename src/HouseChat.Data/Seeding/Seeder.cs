using System.Text.Json;
using System.Text.Json.Serialization;
using HouseChat.Domain;
using HouseChat.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data.Seeding;

// A seed file is JSON: localities, projects (with facts and flats), and optionally users,
// memberships, officials and posts. The hand-curated launch set uses only the first two;
// the development sample file uses all of them.

public sealed class SeedFile
{
    public List<SeedLocality> Localities { get; init; } = [];
    public List<SeedUser> Users { get; init; } = [];
    public List<SeedProject> Projects { get; init; } = [];
    public List<SeedMember> Members { get; init; } = [];
    public List<SeedOfficial> Officials { get; init; } = [];
    public List<SeedPost> Posts { get; init; } = [];
}

public sealed record SeedLocality(string Slug, string Name, string City);

public sealed record SeedUser(string Handle, string Name);

public sealed class SeedProject
{
    /// <summary>Short key other entries use to refer to this project ("riverstone").</summary>
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Locality { get; init; }
    public string? Rera { get; init; }
    /// <summary>Shorthand for a single builder; use Builders for joint ventures.</summary>
    public string? Builder { get; init; }
    public List<SeedBuilderLink> Builders { get; init; } = [];
    /// <summary>Further phases registered separately with MahaRERA, if any.</summary>
    public List<SeedRegistration> Registrations { get; init; } = [];
    public PlaceStatus? Status { get; init; }
    public DateOnly? Possession { get; init; }
    public string? Config { get; init; }
    public PlaceSource Source { get; init; } = PlaceSource.User;
    public string? SourceUrl { get; init; }
    public DateOnly? AsOf { get; init; }
    /// <summary>group → (label → value), in display order.</summary>
    public Dictionary<string, Dictionary<string, string>> Facts { get; init; } = [];
    public List<SeedPhoto> Photos { get; init; } = [];
    /// <summary>Position in the home page's featured carousel, if featured.</summary>
    public int? Featured { get; init; }
    /// <summary>Shows the Residents topic before the project's stage is Ready to move. Applied when the project is first created.</summary>
    public bool ResidentsEnabled { get; init; }
    public List<SeedUnit> Units { get; init; } = [];
    /// <summary>
    /// The project's unit list: flats buyers can claim when they join (section 3.4). Not the same as <see cref="Units"/>,
    /// which are sample home pages. Flat numbers here are moderator-only data; existing flats are skipped.
    /// </summary>
    public List<SeedUnitListing> UnitList { get; init; } = [];
    /// <summary>Per-tower generators (floors, flats per floor, pattern) that add to the same unit list.</summary>
    public List<UnitGenerator> UnitGenerators { get; init; } = [];
}

/// <summary>One flat on a project's unit list. Floor is read from the flat number when omitted.</summary>
public sealed record SeedUnitListing(string? Tower, string Flat, int? Floor = null, string? Config = null);

public sealed record SeedPhoto(string Url, string Caption = "");

/// <summary>An extra RERA registration (phase) of a project, beyond its main "rera".</summary>
public sealed record SeedRegistration(string Rera, string? Name = null, string? Promoter = null, string? Pincode = null, string? SourceUrl = null);

/// <summary>A builder on a project. Role is optional ("JV partner"); the first listed is the lead.</summary>
public sealed record SeedBuilderLink(string Name, string? Role = null);

public sealed class SeedUnit
{
    /// <summary>Referred to as "{projectKey}/{key}".</summary>
    public required string Key { get; init; }
    public string? Tower { get; init; }
    public required string Unit { get; init; }
    public string? Config { get; init; }
    public Dictionary<string, Dictionary<string, string>> Facts { get; init; } = [];
    public List<SeedPhoto> Photos { get; init; } = [];
    public int? Featured { get; init; }
}

public sealed record SeedMember(string User, string Place, MembershipRole Role);

public sealed record SeedOfficial(string User, string Place, OfficialKind Kind);

public sealed class SeedPost
{
    public string Place { get; init; } = "";
    public string Thread { get; init; } = "";
    public required string User { get; init; }
    public PostKind Kind { get; init; } = PostKind.Comment;
    public required string Body { get; init; }
    public int? Rating { get; init; }
    public double HoursAgo { get; init; }
    public List<string> Helpful { get; init; } = [];
    public List<string> Joined { get; init; } = [];
    public List<SeedPhoto> Photos { get; init; } = [];
    /// <summary>Set for a poll (Kind "Poll"); the body is the question.</summary>
    public SeedPoll? Poll { get; init; }
    public List<SeedPost> Replies { get; init; } = [];
}

public sealed class SeedPoll
{
    public bool AllowMultiple { get; init; }
    public bool ShowResultsBeforeVote { get; init; }
    /// <summary>Days after the post's time when voting closes. Null leaves it open.</summary>
    public double? ClosesInDays { get; init; }
    public List<SeedPollOption> Options { get; init; } = [];
}

public sealed class SeedPollOption
{
    public required string Text { get; init; }
    /// <summary>Handles of the people who chose this option.</summary>
    public List<string> Voters { get; init; } = [];
}

/// <summary>What an import created. Units is the number of flats newly added to unit lists (already-listed flats are skipped).</summary>
public sealed record SeedResult(int Places, int Facts, int Posts, int Photos = 0, int Units = 0);

/// <summary>Applies seed files. Safe to run on every start: existing rows are left alone.</summary>
public static class Seeder
{
    /// <summary>Firebase uids of seeded people start with this, so they can never collide with real sign-ins.</summary>
    public const string SeedUidPrefix = "seed:";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<SeedFile> LoadAsync(string path, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<SeedFile>(stream, Json, ct)
               ?? throw new InvalidDataException($"Seed file {path} is empty.");
    }

    public static async Task<SeedResult> ApplyAsync(HouseChatDb db, SeedFile seed, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(seed);
        int newPlaces = 0, newFacts = 0, newPosts = 0, newPhotos = 0, newUnits = 0;

        var localities = new Dictionary<string, Locality>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in seed.Localities)
        {
            var row = await db.Localities.SingleOrDefaultAsync(x => x.Slug == l.Slug, ct);
            if (row is null) db.Localities.Add(row = new Locality { Slug = l.Slug, Name = l.Name, City = l.City });
            localities[l.Slug] = row;
        }

        var users = new Dictionary<string, User>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in seed.Users)
        {
            var uid = SeedUidPrefix + u.Handle;
            var row = await db.Users.SingleOrDefaultAsync(x => x.FirebaseUid == uid, ct);
            if (row is null) db.Users.Add(row = new User { FirebaseUid = uid, Handle = u.Handle, DisplayName = u.Name });
            users[u.Handle] = row;
        }
        await db.SaveChangesAsync(ct);

        var places = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in seed.Projects)
        {
            if (!localities.TryGetValue(p.Locality, out var locality))
                throw new InvalidDataException($"Project '{p.Key}' names unknown locality '{p.Locality}'.");
            var asOf = p.AsOf is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : now;

            var candidate = Place.NewProject(p.Name, locality, p.Rera, p.Status, p.Possession, p.Config, p.Source);
            var project = await db.Places.Include(x => x.Facts).Include(x => x.Photos).SingleOrDefaultAsync(x => x.CanonicalKey == candidate.CanonicalKey, ct);
            if (project is null)
            {
                candidate.ResidentsEnabled = p.ResidentsEnabled;
                db.Places.Add(project = candidate);
                newPlaces++;
            }
            newFacts += AddFacts(project, p.Facts, p.Source, p.SourceUrl, asOf);
            newPhotos += AddPhotos(project, p.Photos, p.Source);
            project.FeaturedRank ??= p.Featured;
            if (p.Source == PlaceSource.Rera && !string.IsNullOrWhiteSpace(p.Rera))
            {
                var regs = await db.ProjectRegistrations.Where(r => r.PlaceId == project.Id).ToListAsync(ct);
                if (project.Id == 0 || regs.Count == 0)
                {
                    // Prefer the registry's exact wording when the file records it.
                    string? Legal(string key) => p.Facts.TryGetValue(FactGroups.Legal, out var legal) && legal.TryGetValue(key, out var v) ? v : null;
                    project.AddRegistration(p.Rera, Legal("Registered name") ?? p.Name, Legal("Promoter"), Legal("Pincode"), p.SourceUrl, asOf);
                }
            }
            foreach (var r in p.Registrations)
            {
                var rera = Normalize.Rera(r.Rera);
                if (!await db.ProjectRegistrations.AnyAsync(x => x.ReraId == rera, ct))
                    project.AddRegistration(r.Rera, r.Name, r.Promoter, r.Pincode, r.SourceUrl, asOf);
            }
            await LinkBuildersAsync(db, project, p, ct);
            await db.SaveChangesAsync(ct);
            places[p.Key] = project;

            foreach (var u in p.Units)
            {
                var unitCandidate = Place.NewUnit(project, u.Tower, u.Unit, config: u.Config);
                var unit = await db.Places.Include(x => x.Facts).Include(x => x.Photos).SingleOrDefaultAsync(x => x.CanonicalKey == unitCandidate.CanonicalKey, ct);
                if (unit is null)
                {
                    db.Places.Add(unit = unitCandidate);
                    unit.Source = p.Source;
                    newPlaces++;
                }
                newFacts += AddFacts(unit, u.Facts, p.Source, p.SourceUrl, asOf);
                newPhotos += AddPhotos(unit, u.Photos, p.Source);
                unit.FeaturedRank ??= u.Featured;
                places[$"{p.Key}/{u.Key}"] = unit;
            }
            await db.SaveChangesAsync(ct);

            var listed = p.UnitList.Select(x => new UnitInput(x.Tower, x.Flat, x.Floor, x.Config))
                .Concat(p.UnitGenerators.SelectMany(g => g.Validate() is { } bad
                    ? throw new InvalidDataException($"Project '{p.Key}' unit generator for tower '{g.Tower}': {bad}")
                    : g.Generate()))
                .ToList();
            if (listed.Count > 0) newUnits += (await UnitListing.AddAsync(db, project.Id, listed, ct)).Added;
        }

        Place PlaceFor(string key) => places.TryGetValue(key, out var x) ? x : throw new InvalidDataException($"Unknown place '{key}'.");
        User UserFor(string handle) => users.TryGetValue(handle, out var x) ? x : throw new InvalidDataException($"Unknown user '{handle}'.");

        foreach (var m in seed.Members)
        {
            var (user, place) = (UserFor(m.User), PlaceFor(m.Place));
            if (!await db.Memberships.AnyAsync(x => x.UserId == user.Id && x.PlaceId == place.Id, ct))
                db.Memberships.Add(new Membership { UserId = user.Id, PlaceId = place.Id, Role = m.Role, CreatedAt = now });
        }

        foreach (var o in seed.Officials)
        {
            var (user, place) = (UserFor(o.User), PlaceFor(o.Place));
            if (!await db.PlaceOfficials.AnyAsync(x => x.UserId == user.Id && x.PlaceId == place.Id && x.Kind == o.Kind, ct))
                db.PlaceOfficials.Add(new PlaceOfficial
                {
                    UserId = user.Id, PlaceId = place.Id, Kind = o.Kind,
                    Status = OfficialStatus.Verified, VerifiedAt = now, EvidenceRef = "seed", CreatedAt = now,
                });
        }
        await db.SaveChangesAsync(ct);

        // Posts are only seeded into pages that have none, so re-running never duplicates a discussion.
        var seededPlaceIds = places.Values.Select(p => p.Id).ToList();
        var withPosts = (await db.Posts.Where(x => seededPlaceIds.Contains(x.PlaceId)).Select(x => x.PlaceId).Distinct().ToListAsync(ct)).ToHashSet();

        foreach (var group in seed.Posts.GroupBy(p => p.Place, StringComparer.OrdinalIgnoreCase))
        {
            var place = PlaceFor(group.Key);
            if (withPosts.Contains(place.Id))
            {
                newPhotos += await BackfillPostPhotosAsync(place, group);
                continue;
            }
            var threads = await db.Threads.Where(t => t.PlaceId == place.Id).ToDictionaryAsync(t => t.Key, ct);

            foreach (var sp in group)
            {
                var threadKey = string.IsNullOrEmpty(sp.Thread) ? (place.Kind == PlaceKind.Project ? TopicKeys.Owners : "main") : sp.Thread;
                // Seed files written before General was split name a topic that is gone: it lands where old links land.
                if (place.Kind == PlaceKind.Project && ThreadCatalog.Renamed.TryGetValue(threadKey, out var renamed)) threadKey = renamed;
                if (!threads.TryGetValue(threadKey, out var thread))
                    throw new InvalidDataException($"Place '{group.Key}' has no thread '{threadKey}'.");
                var root = NewPost(sp, thread, place, null);
                db.Posts.Add(root);
                await db.SaveChangesAsync(ct);
                newPosts++;
                newPhotos += root.Photos.Count;
                AddReactions(root, sp);
                AddPollVotes(root, sp);
                foreach (var reply in sp.Replies)
                {
                    var r = NewPost(reply, thread, place, root.Id);
                    db.Posts.Add(r);
                    await db.SaveChangesAsync(ct);
                    newPosts++;
                    newPhotos += r.Photos.Count;
                    AddReactions(r, reply);
                }
            }
            await db.SaveChangesAsync(ct);
        }

        return new SeedResult(newPlaces, newFacts, newPosts, newPhotos, newUnits);

        Post NewPost(SeedPost sp, DiscussionThread thread, Place place, long? parentId)
        {
            var post = new Post
            {
                ThreadId = thread.Id,
                PlaceId = place.Id,
                UserId = UserFor(sp.User).Id,
                ParentId = parentId,
                Kind = sp.Kind,
                Body = sp.Body.Trim(),
                Rating = sp.Rating,
                CreatedAt = now.AddHours(-sp.HoursAgo),
            }.WithPhotos(sp.Photos);
            if (sp.Poll is { } poll)
            {
                post.Poll = new Poll
                {
                    AllowMultiple = poll.AllowMultiple,
                    ShowResultsBeforeVote = poll.ShowResultsBeforeVote,
                    ClosesAt = poll.ClosesInDays is { } days ? post.CreatedAt.AddDays(days) : null,
                };
                for (var i = 0; i < poll.Options.Count; i++)
                    post.Poll.Options.Add(new PollOption { Text = poll.Options[i].Text.Trim(), Sort = i });
            }
            return post;
        }

        // Votes need the option ids, so they are written after the poll's post is saved.
        void AddPollVotes(Post post, SeedPost sp)
        {
            if (sp.Poll is null || post.Poll is null) return;
            var options = post.Poll.Options.OrderBy(o => o.Sort).ToList();
            for (var i = 0; i < sp.Poll.Options.Count; i++)
                foreach (var h in sp.Poll.Options[i].Voters)
                    db.PollVotes.Add(new PollVote { PollId = post.Id, OptionId = options[i].Id, UserId = UserFor(h).Id, CreatedAt = post.CreatedAt });
        }

        // Pages seeded before posts could carry photos: attach the photos to the matching seeded post.
        async Task<int> BackfillPostPhotosAsync(Place place, IEnumerable<SeedPost> posts)
        {
            var added = 0;
            foreach (var sp in posts.SelectMany(p => p.Replies.Prepend(p)).Where(p => p.Photos.Count > 0))
            {
                var body = sp.Body.Trim();
                var post = await db.Posts.Include(x => x.Photos).FirstOrDefaultAsync(x => x.PlaceId == place.Id && x.Body == body, ct);
                if (post is null) continue;
                foreach (var ph in sp.Photos.Where(ph => post.Photos.All(x => x.Url != ph.Url)))
                {
                    post.Photos.Add(new PostPhoto { Url = ph.Url, Caption = ph.Caption, Sort = post.Photos.Count });
                    added++;
                }
            }
            await db.SaveChangesAsync(ct);
            return added;
        }

        void AddReactions(Post post, SeedPost sp)
        {
            foreach (var h in sp.Helpful) db.Reactions.Add(new Reaction { PostId = post.Id, UserId = UserFor(h).Id, Type = ReactionType.Helpful });
            foreach (var h in sp.Joined) db.Reactions.Add(new Reaction { PostId = post.Id, UserId = UserFor(h).Id, Type = ReactionType.Join });
        }
    }

    /// <summary>
    /// Finds or creates each builder by canonical key (or exact name) and links it to the project in order.
    /// Links that already exist are kept as they are; missing ones are added.
    /// </summary>
    private static async Task LinkBuildersAsync(HouseChatDb db, Place project, SeedProject p, CancellationToken ct)
    {
        var links = p.Builders.Count > 0 ? p.Builders : p.Builder is { Length: > 0 } single ? [new SeedBuilderLink(single)] : [];
        if (links.Count == 0) return;
        var linked = project.Id == 0
            ? []
            : (await db.ProjectBuilders.Where(x => x.PlaceId == project.Id).Select(x => x.BuilderId).ToListAsync(ct)).ToHashSet();

        for (var i = 0; i < links.Count; i++)
        {
            var key = CanonicalKeys.Builder(links[i].Name);
            var name = links[i].Name.Trim();
            var builder = db.Builders.Local.FirstOrDefault(x => x.CanonicalKey == key)
                          ?? await db.Builders.FirstOrDefaultAsync(x => x.CanonicalKey == key || EF.Functions.ILike(x.Name, EscapeLike(name), "\\"), ct);
            if (builder is null) db.Builders.Add(builder = Builder.New(name));
            if (builder.Id != 0 && linked.Contains(builder.Id)) continue;
            project.Builders.Add(new ProjectBuilder { Builder = builder, Sort = i, Role = links[i].Role });
        }
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static Post WithPhotos(this Post post, List<SeedPhoto> photos)
    {
        foreach (var ph in photos) post.Photos.Add(new PostPhoto { Url = ph.Url, Caption = ph.Caption, Sort = post.Photos.Count });
        return post;
    }

    private static int AddPhotos(Place place, List<SeedPhoto> photos, PlaceSource source)
    {
        var added = 0;
        foreach (var photo in photos)
        {
            if (place.Photos.Any(x => x.Url == photo.Url)) continue;
            place.Photos.Add(new PlacePhoto { Url = photo.Url, Caption = photo.Caption, Sort = place.Photos.Count, Source = source });
            added++;
        }
        return added;
    }

    private static int AddFacts(Place place, Dictionary<string, Dictionary<string, string>> facts, PlaceSource source, string? url, DateTimeOffset asOf)
    {
        var added = 0;
        foreach (var (group, entries) in facts)
        foreach (var (key, value) in entries)
        {
            if (place.Facts.Any(f => f.Group == group && f.Key == key && f.Source == source)) continue;
            place.Facts.Add(new PlaceFact { Group = group, Key = key, Value = value, Source = source, SourceUrl = url, AsOf = asOf });
            added++;
        }
        return added;
    }
}
