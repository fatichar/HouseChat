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
