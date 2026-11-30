using HouseChat.Domain.Identity;

namespace HouseChat.Domain;

/// <summary>
/// One row = one post. Create places only through the factories so the canonical
/// key, public slug and fixed threads are always set consistently.
/// </summary>
public class Place
{
    public long Id { get; set; }
    public PlaceKind Kind { get; set; }
    public required string CanonicalKey { get; set; }
    public required string PublicSlug { get; set; }
    public required string Name { get; set; }
    public long? ParentId { get; set; }
    public Place? Parent { get; set; }
    public long LocalityId { get; set; }
    public Locality? Locality { get; set; }
    /// <summary>The first RERA registration (projects); a project's other phases are in <see cref="Registrations"/>.</summary>
    public string? ReraId { get; set; }
    public string? Tower { get; set; }
    public int? Floor { get; set; }

    /// <summary>
    /// The flat number. Stored only so duplicates can be detected. Never render it,
    /// never return it from an API, never put it in a URL.
    /// </summary>
    public string? UnitNoPrivate { get; set; }

    public string? Address { get; set; }
    public string? Config { get; set; }
    public PlaceStatus? Status { get; set; }
    public DateOnly? PossessionDate { get; set; }
    public PlaceSource Source { get; set; } = PlaceSource.User;
    public bool Verified { get; set; }
    public long? CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Position in the home page's featured carousel (1 = first); null = not featured. Set by moderators.
    /// Editorial only: if featuring is ever sold, paid slots must be labelled as such.
    /// </summary>
    public int? FeaturedRank { get; set; }
    /// <summary>Set when a moderator merged this place into another.</summary>
    public long? MergedIntoId { get; set; }
    /// <summary>
    /// False while a claimed home page is private (section 3.4): only its claimants can see it. Everything else is published.
    /// Read services must go through <c>PlaceVisibility</c> rather than testing this directly.
    /// </summary>
    public bool IsPublished { get; set; } = true;
    /// <summary>Projects only: a moderator turned the Residents topic on (for a project handing over in phases). Ready projects have it anyway.</summary>
    public bool ResidentsEnabled { get; set; }
    public long? PublishedById { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>The Residents topic is shown (and open to post in) once the project is ready to move, or when a moderator turned it on.</summary>
    public bool ResidentsOpen => Kind == PlaceKind.Project && (ResidentsEnabled || Status is PlaceStatus.Ready or PlaceStatus.Occupied);

    public List<DiscussionThread> Threads { get; } = [];
    public List<PlaceFact> Facts { get; } = [];
    public List<PlacePhoto> Photos { get; } = [];
    /// <summary>Projects only: who builds it, lead first. A flat's builders are its project's.</summary>
    public List<ProjectBuilder> Builders { get; } = [];
    /// <summary>Projects only: every RERA registration (phase) of this project, first one = <see cref="ReraId"/>.</summary>
    public List<ProjectRegistration> Registrations { get; } = [];

    /// <summary>
    /// Links a RERA registration to this project. The first one becomes the project's RERA number and marks it
    /// verified (it exists in the registry). Adding one the project already has is a no-op.
    /// </summary>
    public ProjectRegistration AddRegistration(string reraId, string? registeredName = null, string? promoter = null,
        string? pincode = null, string? sourceUrl = null, DateTimeOffset? asOf = null)
    {
        if (Kind != PlaceKind.Project) throw new InvalidOperationException("Only projects have RERA registrations.");
        var rera = Normalize.Rera(reraId);
        if (rera.Length < 6) throw new ArgumentException("That doesn't look like a RERA number.", nameof(reraId));
        var existing = Registrations.FirstOrDefault(r => r.ReraId == rera);
        if (existing is not null) return existing;
        var reg = new ProjectRegistration
        {
            ReraId = rera, RegisteredName = registeredName?.Trim(), Promoter = promoter?.Trim(), Pincode = pincode?.Trim(),
            SourceUrl = sourceUrl, Sort = Registrations.Count, AsOf = asOf ?? DateTimeOffset.UtcNow,
        };
        Registrations.Add(reg);
        ReraId ??= rera;
        Verified = true;
        return reg;
    }

    /// <summary>What the page header shows. For flats: "Tower C · floor 12 · 3 BHK".</summary>
    public string DisplayName => Kind == PlaceKind.Property && ParentId is not null ? UnitLabel(Tower, Floor, Config) : Name;

    public static Place NewProject(
        string name, Locality locality, string? reraId = null,
        PlaceStatus? status = null, DateOnly? possession = null, string? config = null,
        PlaceSource source = PlaceSource.User, long? createdById = null)
    {
        ArgumentNullException.ThrowIfNull(locality);
        var place = new Place
        {
            Kind = PlaceKind.Project,
            CanonicalKey = CanonicalKeys.Project(name, locality.City, locality.Slug, reraId),
            PublicSlug = ProjectSlug(name, locality.Slug),
            Name = name.Trim(),
            LocalityId = locality.Id,
            Locality = locality,
            ReraId = string.IsNullOrWhiteSpace(reraId) ? null : Normalize.Rera(reraId),
            Status = status,
            PossessionDate = possession,
            Config = config,
            Source = source,
            Verified = source == PlaceSource.Rera,
            CreatedById = createdById,
        };
        place.AddThreads();
        return place;
    }

    /// <summary>A flat in a saved project (the project's Id must be assigned).</summary>
    public static Place NewUnit(Place project, string? tower, string unitNo, int? floor = null, string? config = null, long? createdById = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.Kind != PlaceKind.Project) throw new ArgumentException("A flat must belong to a project.", nameof(project));
        if (project.Id == 0) throw new ArgumentException("Save the project before adding flats to it.", nameof(project));
        floor ??= GuessFloor(Normalize.Unit(unitNo, tower));
        var place = new Place
        {
            Kind = PlaceKind.Property,
            CanonicalKey = CanonicalKeys.Unit(project.Id, tower, unitNo),
            PublicSlug = Slugs.ForUnit(project.PublicSlug, tower, floor, config),
            Name = $"{UnitLabel(tower, floor, config)}, {project.Name}",
            ParentId = project.Id,
            LocalityId = project.LocalityId,
            Tower = string.IsNullOrWhiteSpace(tower) ? null : tower.Trim(),
            Floor = floor,
            UnitNoPrivate = unitNo.Trim(),
            Status = project.Status,
            Config = config,
            CreatedById = createdById,
        };
        place.AddThreads();
        return place;
    }

    /// <summary>"Riverstone Heights" in Kharadi → "riverstone-heights-kharadi"; "Ganga Altus Kharadi" stays "ganga-altus-kharadi".</summary>
    public static string ProjectSlug(string name, string localitySlug)
    {
        var slug = Slugs.From(name);
        var hasLocality = $"-{slug}-".Contains($"-{localitySlug}-", StringComparison.Ordinal);
        return hasLocality ? slug : $"{slug}-{localitySlug}";
    }

    /// <summary>Indian flat numbers usually encode the floor: "1203" → 12, "504" → 5.</summary>
    public static int? GuessFloor(string normalizedUnit)
    {
        var digits = new string(normalizedUnit.TakeWhile(char.IsDigit).ToArray());
        if (digits.Length is < 3 or > 4) return null;
        return int.Parse(digits[..^2], System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string UnitLabel(string? tower, int? floor, string? config)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(tower)) parts.Add($"Tower {Normalize.Tower(tower).ToUpperInvariant()}");
        if (floor is not null) parts.Add(floor == 0 ? "ground floor" : $"floor {floor}");
        if (!string.IsNullOrWhiteSpace(config)) parts.Add(config.Trim());
        return parts.Count == 0 ? "Flat" : string.Join(" · ", parts);
    }

    private void AddThreads()
    {
        var templates = ThreadCatalog.For(Kind);
        for (var i = 0; i < templates.Count; i++)
            Threads.Add(new DiscussionThread { Key = templates[i].Key, Title = templates[i].Title, Blurb = templates[i].Blurb, Sort = i });
    }
}
