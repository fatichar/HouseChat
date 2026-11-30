namespace HouseChat.Domain;

public class User
{
    public long Id { get; set; }
    /// <summary>Firebase Authentication uid. Firebase is only the identity provider; sessions are ours.</summary>
    public required string FirebaseUid { get; set; }
    public required string DisplayName { get; set; }
    public required string Handle { get; set; }
    public string? AvatarUrl { get; set; }
    public bool IsModerator { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A developer or promoter. Projects link to one or more builders (joint ventures), in order: the first is the lead.
/// Builder officials (verified representatives) and a builder discussion come later.
/// </summary>
public class Builder
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string Slug { get; set; }
    /// <summary>Normalised name (CanonicalKeys.Builder), held UNIQUE so the same company has one page.</summary>
    public required string CanonicalKey { get; set; }
    /// <summary>Set when a moderator merged this builder into another.</summary>
    public long? MergedIntoId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public static Builder New(string name) => new()
    {
        Name = name.Trim(),
        Slug = Identity.Slugs.From(name),
        CanonicalKey = Identity.CanonicalKeys.Builder(name),
    };
}

/// <summary>
/// One MahaRERA registration of a project. Large societies register each phase or tower separately
/// (Gera's Planet of Joy: Project I to IV), but it is still one place with one discussion, so a project
/// holds all its registrations. A RERA number belongs to exactly one project (UNIQUE).
/// </summary>
public class ProjectRegistration
{
    public long Id { get; set; }
    public long PlaceId { get; set; }
    /// <summary>Normalised RERA number, e.g. "P52100031802".</summary>
    public required string ReraId { get; set; }
    /// <summary>Name as registered with MahaRERA, kept exactly ("Geras Planet of Joy Project I").</summary>
    public string? RegisteredName { get; set; }
    /// <summary>Promoter as registered.</summary>
    public string? Promoter { get; set; }
    public string? Pincode { get; set; }
    /// <summary>The registration's page on MahaRERA.</summary>
    public string? SourceUrl { get; set; }
    public int Sort { get; set; }
    public DateTimeOffset AsOf { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A builder's part in a project. Sort 0 is the lead developer; Role labels the rest ("JV partner", "Land owner").</summary>
public class ProjectBuilder
{
    public long PlaceId { get; set; }
    public long BuilderId { get; set; }
    public Builder? Builder { get; set; }
    public int Sort { get; set; }
    public string? Role { get; set; }
}

public class Locality
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string City { get; set; }
    public required string Slug { get; set; }
}

/// <summary>Grouped, sourced details shown in collapsed sections ("Overview", "Construction", ...).</summary>
public class PlaceFact
{
    public long Id { get; set; }
    public long PlaceId { get; set; }
    public required string Group { get; set; }
    public required string Key { get; set; }
    public required string Value { get; set; }
    public PlaceSource Source { get; set; }
    public string? SourceUrl { get; set; }
    public DateTimeOffset AsOf { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A photo of a place, shown in the page's carousel. Url points at object storage (R2/B2) in
/// production; seed data uses files served by the web host.
/// </summary>
public class PlacePhoto
{
    public long Id { get; set; }
    public long PlaceId { get; set; }
    public required string Url { get; set; }
    public string Caption { get; set; } = "";
    public int Sort { get; set; }
    public PlaceSource Source { get; set; } = PlaceSource.User;
    public long? AddedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Old slugs that redirect to a place after a merge or rename, so shared links keep working.</summary>
public class PlaceAlias
{
    public required string Slug { get; set; }
    public long PlaceId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Membership
{
    public long UserId { get; set; }
    public long PlaceId { get; set; }
    public MembershipRole Role { get; set; }
    /// <summary>
    /// A tenant / resident's flat on this project, recorded privately. It is not a claim: no home page, no access to the owners'
    /// private page, notes or photos, no approval. Null for every other role and when the tenant gave none. Never shown.
    /// </summary>
    public long? UnitId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A verified owner (property) or builder representative (project). They get a badge and
/// notifications, and can never delete, hide or pin other people's posts. Verification ships later.
/// </summary>
public class PlaceOfficial
{
    public long Id { get; set; }
    public long PlaceId { get; set; }
    public long UserId { get; set; }
    public OfficialKind Kind { get; set; }
    public OfficialStatus Status { get; set; } = OfficialStatus.Pending;
    public string? EvidenceRef { get; set; }
    public long? VerifiedById { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class DiscussionThread
{
    public long Id { get; set; }
    public long PlaceId { get; set; }
    public required string Key { get; set; }
    public required string Title { get; set; }
    public string Blurb { get; set; } = "";
    public int Sort { get; set; }
}

public class Post
{
    public long Id { get; set; }
    public long ThreadId { get; set; }
    public long PlaceId { get; set; }
    public long UserId { get; set; }
    /// <summary>Replies are one level deep.</summary>
    public long? ParentId { get; set; }
    public PostKind Kind { get; set; } = PostKind.Comment;
    public required string Body { get; set; }
    /// <summary>1–5, reviews only. One top-level review per user per place.</summary>
    public int? Rating { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EditedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    /// <summary>Photos attached to the message (site progress, a leak, a defect). Shown in the bubble.</summary>
    public List<PostPhoto> Photos { get; } = [];
    /// <summary>Set for a poll message (Kind = Poll). The body is the question.</summary>
    public Poll? Poll { get; set; }
}

/// <summary>
/// A poll attached to a chat message. Single-choice polls show radio buttons, multi-choice polls show
/// checkboxes. Each person has at most one set of choices (PollVote rows); changing a vote replaces it.
/// </summary>
public class Poll
{
    public long PostId { get; set; }
    public bool AllowMultiple { get; set; }
    /// <summary>When voting stops. Null means open until someone closes it.</summary>
    public DateTimeOffset? ClosesAt { get; set; }
    /// <summary>Show the tallies before someone has voted. Otherwise they appear after voting or once closed.</summary>
    public bool ShowResultsBeforeVote { get; set; }
    public List<PollOption> Options { get; } = [];
}

public class PollOption
{
    public long Id { get; set; }
    public long PollId { get; set; }
    public required string Text { get; set; }
    public int Sort { get; set; }
}

public class PollVote
{
    public long PollId { get; set; }
    public long OptionId { get; set; }
    public long UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class PostPhoto
{
    public long Id { get; set; }
    public long PostId { get; set; }
    public required string Url { get; set; }
    public string Caption { get; set; } = "";
    public int Sort { get; set; }
}

public class Reaction
{
    public long PostId { get; set; }
    public long UserId { get; set; }
    public ReactionType Type { get; set; }
}

public class Report
{
    public long Id { get; set; }
    public long ReporterId { get; set; }
    public ReportKind Kind { get; set; }
    public long PlaceId { get; set; }
    /// <summary>For duplicates: the other page that is the same place.</summary>
    public long? OtherPlaceId { get; set; }
    public long? PostId { get; set; }
    public string? Note { get; set; }
    public ReportStatus Status { get; set; } = ReportStatus.Open;
    public long? HandledById { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Audit row for a moderator merge, so a merge can be reviewed or undone by hand.</summary>
public class Merge
{
    public long Id { get; set; }
    public long FromPlaceId { get; set; }
    public long IntoPlaceId { get; set; }
    public long ModeratorId { get; set; }
    public string SummaryJson { get; set; } = "{}";
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// One flat on the project's unit list, filled in by moderators. Buyers pick their flat from it when joining; the first
/// claim creates the flat's private home page (<see cref="HomePlaceId"/>). The flat number is never shown to members.
/// </summary>
public class ProjectUnit
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public string? Tower { get; set; }
    /// <summary>
    /// The flat number. Moderators see it in the console only. Never render it to members, never return it
    /// from a read model or API, never put it in a URL.
    /// </summary>
    public required string UnitNoPrivate { get; set; }
    public int? Floor { get; set; }
    public string? Config { get; set; }
    /// <summary>CanonicalKeys.Unit(project, tower, flat), held UNIQUE so a flat is listed once.</summary>
    public required string CanonicalKey { get; set; }
    /// <summary>The flat's home page, set on the first claim.</summary>
    public long? HomePlaceId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>A unit for a saved project; floor is read from the flat number when not given.</summary>
    public static ProjectUnit New(long projectId, string? tower, string unitNo, int? floor = null, string? config = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitNo);
        var normalised = Identity.Normalize.Unit(unitNo, tower);
        return new ProjectUnit
        {
            ProjectId = projectId,
            Tower = string.IsNullOrWhiteSpace(tower) ? null : tower.Trim(),
            UnitNoPrivate = unitNo.Trim(),
            Floor = floor ?? Place.GuessFloor(normalised),
            Config = string.IsNullOrWhiteSpace(config) ? null : config.Trim(),
            CanonicalKey = Identity.CanonicalKeys.Unit(projectId, tower, unitNo),
        };
    }
}

/// <summary>Someone who says this is their flat. Several people may claim one flat (co-owners). Never public.</summary>
public class UnitClaim
{
    public long UnitId { get; set; }
    public long UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public ClaimStatus Status { get; set; } = ClaimStatus.Accepted;
    /// <summary>The claimant who accepted or declined it. Null while pending, when accepted at once (first claim), or when a moderator decided.</summary>
    public long? DecidedById { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}

/// <summary>A private note on a home page. Only claimants ever see it, even after the page is published.</summary>
public class HomeNote
{
    public long Id { get; set; }
    public long PlaceId { get; set; }
    public long UserId { get; set; }
    public required string Body { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EditedAt { get; set; }
}

/// <summary>A private photo of a home. Only claimants ever see it, even after the page is published.</summary>
public class HomePhoto
{
    public long Id { get; set; }
    public long PlaceId { get; set; }
    public required string Url { get; set; }
    public string Caption { get; set; } = "";
    public long? AddedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// One cell of the posting policy (section 3.5): what a role may do in a topic. <see cref="ProjectId"/> null is the global
/// policy; a row with a project id overrides that one cell for that project. UNIQUE(project_id, topic_key, role), NULLs not distinct.
/// <see cref="TopicKey"/> is a topic key or <see cref="TopicKeys.PetitionStart"/> / <see cref="TopicKeys.PetitionSign"/>.
/// </summary>
public class TopicPolicy
{
    public long Id { get; set; }
    public long? ProjectId { get; set; }
    public required string TopicKey { get; set; }
    public MembershipRole Role { get; set; }
    public TopicAccess Permission { get; set; }
}

/// <summary>A petition on a project's Board. Its card is a post in a topic thread (<see cref="PostId"/>); replies there are the discussion.</summary>
public class Petition
{
    public long Id { get; set; }
    public long PlaceId { get; set; }
    public long ThreadId { get; set; }
    public long PostId { get; set; }
    public long OrganiserId { get; set; }
    public required string Title { get; set; }
    public required string Body { get; set; }
    public required string AddressedTo { get; set; }
    public DateTimeOffset? ClosesAt { get; set; }
    /// <summary>The roles who may sign, chosen by the organiser from what the policy allows. Never builder rep, broker or finance.</summary>
    public List<MembershipRole> AllowedRoles { get; set; } = [];
    public PetitionStatus Status { get; set; } = PetitionStatus.Open;
    public string? Outcome { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ClosedAt { get; set; }
}

/// <summary>
/// One person's signature. The name is the one they typed when signing (kept even if the display name changes later).
/// <see cref="UnitId"/> comes from their accepted flat claim, if any; it feeds "flats covered" and, only when
/// <see cref="IncludeFlatNo"/> is set, the organiser's export. A withdrawn signature keeps its row (<see cref="WithdrawnAt"/>).
/// </summary>
public class PetitionSignature
{
    public long PetitionId { get; set; }
    public long UserId { get; set; }
    public required string SignedName { get; set; }
    public MembershipRole Role { get; set; }
    public long? UnitId { get; set; }
    public bool IncludeFlatNo { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? WithdrawnAt { get; set; }
}

/// <summary>A short status update on a petition ("Sent to builder on 2 Dec"). Organiser only.</summary>
public class PetitionUpdate
{
    public long Id { get; set; }
    public long PetitionId { get; set; }
    public required string Body { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
