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
