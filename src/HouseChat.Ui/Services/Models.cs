using HouseChat.Domain;

namespace HouseChat.Ui.Services;

// View models the UI renders. None of them carries a flat number: Place.UnitNoPrivate
// never leaves the data layer. Tests serialise every one of these to check that.

/// <summary>The feed shows projects or homes, never both: a home belongs to a project, so mixing them repeats places.</summary>
public enum FeedKind { Projects, Homes }

public enum StatusFilter { Any, UnderConstruction, Ready }

public sealed record FeedQuery(
    string? Search = null,
    FeedKind Kind = FeedKind.Projects,
    StatusFilter Status = StatusFilter.Any,
    string? Locality = null,
    int Page = 1,
    string? City = null);

public sealed record FeedPage(
    IReadOnlyList<PlaceCard> Items,
    bool HasMore,
    IReadOnlyList<LocalityLink> Localities,
    IReadOnlyList<BuilderMatch>? Builders = null);

/// <summary>A builder whose name matches the search; shown above the matching projects.</summary>
public sealed record BuilderMatch(string Slug, string Name, int Projects);

/// <summary>A builder on a project page: lead first, with the role for partners ("JV partner").</summary>
public sealed record BuilderRef(string Slug, string Name, string? Role);

/// <summary>A builder's page: its projects on HouseChat and a summary of their record.</summary>
public sealed record BuilderDetail(
    string Slug,
    string Name,
    double? Rating,
    int ReviewCount,
    int RatedProjects,
    int PostCount,
    int Delayed,
    int UnderConstruction,
    IReadOnlyList<BuilderProject> Projects);

public sealed record BuilderProject(
    string Slug,
    string Title,
    string LocalityName,
    string City,
    PlaceStatus? Status,
    DateOnly? Possession,
    string? RevisedCompletion,
    string? Role,
    bool Lead,
    double? Rating,
    int PostCount,
    string? PhotoUrl);

public sealed record BuilderLookup(BuilderDetail? Builder, string? RedirectToSlug)
{
    public static readonly BuilderLookup Missing = new(null, null);
}

/// <summary>A slide in the home page's featured carousel: a project or a home, with its first photo.</summary>
public sealed record FeaturedItem(
    string Slug,
    PlaceKind Kind,
    string Title,
    string? ParentTitle,
    string LocalityName,
    string? Builder,
    PlaceStatus? Status,
    DateOnly? Possession,
    string? PhotoUrl,
    int PostCount,
    double? Rating);

public sealed record LocalityLink(string Slug, string Name, int Places);

public sealed record PlaceCard(
    string Slug,
    PlaceKind Kind,
    string Title,
    string? ParentTitle,
    string LocalityName,
    string? Builder,
    PlaceStatus? Status,
    DateOnly? Possession,
    bool ReraVerified,
    string? Config,
    int PostCount,
    int MemberCount,
    double? Rating,
    int ReviewCount,
    PostSnippet? Latest,
    string? PhotoUrl = null);

public sealed record PostSnippet(string AuthorHandle, string Body, DateTimeOffset At);

public sealed record PlaceRef(string Slug, string Title);

public sealed record PlaceDetail(
    long Id,
    string Slug,
    PlaceKind Kind,
    string Title,
    PlaceRef? Parent,
    string LocalityName,
    string LocalitySlug,
    string City,
    string? Builder,
    PlaceStatus? Status,
    DateOnly? Possession,
    string? ReraId,
    bool Verified,
    PlaceSource Source,
    string? Config,
    FactView? WorkDone,
    double? Rating,
    int ReviewCount,
    int MemberCount,
    int PostCount,
    int UnitCount,
    IReadOnlyList<FactGroup> Facts,
    IReadOnlyList<ThreadSummary> Threads,
    IReadOnlyList<OfficialKind> Officials,
    IReadOnlyList<PhotoView>? Photos = null,
    IReadOnlyList<BuilderRef>? Builders = null,
    IReadOnlyList<RegistrationView>? Registrations = null,
    bool IsPublished = true);

/// <summary>A project's MahaRERA registration (one per phase for big societies).</summary>
public sealed record RegistrationView(string ReraId, string? RegisteredName, string? Promoter, string? SourceUrl);

public sealed record PhotoView(string Url, string Caption, PlaceSource Source);

public sealed record FactGroup(string Name, IReadOnlyList<FactView> Facts);

public sealed record FactView(string Key, string Value, PlaceSource Source, string? SourceUrl, DateTimeOffset AsOf);

public sealed record ThreadSummary(string Key, string Title, string Blurb, int PostCount, PostSnippet? Latest = null);

/// <summary>Result of opening a page by slug: the page, a redirect (merged or renamed), or nothing.</summary>
public sealed record PlaceLookup(PlaceDetail? Place, string? RedirectToSlug)
{
    public static readonly PlaceLookup Missing = new(null, null);
}

public sealed record AuthorView(string DisplayName, string Handle, MembershipRole? Role, OfficialKind? Official);

public sealed record PostView(
    long Id,
    PostKind Kind,
    string? ThreadKey,
    string Body,
    int? Rating,
    DateTimeOffset CreatedAt,
    bool Edited,
    AuthorView Author,
    int Helpful,
    int Joined,
    IReadOnlyList<PostView> Replies,
    IReadOnlyList<PhotoView>? Photos = null);

/// <summary>
/// One message in a chat-style topic. Replies are messages too, quoting what they answer; <see cref="ParentId"/> is the
/// top-level message a reply answers (reply to <c>ParentId ?? Id</c>). <see cref="Mine"/> and <see cref="MyReactions"/>
/// describe the signed-in viewer, to show edit/delete and highlighted reaction buttons. <see cref="ThreadKey"/> is the topic the
/// message is in, so a live chat can tell whether an event on its page belongs to it. For a petition card (Kind = Petition) <see cref="Petition"/> carries the live counts. A <see cref="Deleted"/> message is a
/// placeholder ("Message deleted") that keeps its place and author; its body, photos, poll, quote and reactions are left out.
/// </summary>
public sealed record ChatMessage(
    long Id,
    PostKind Kind,
    string Body,
    int? Rating,
    DateTimeOffset CreatedAt,
    bool Edited,
    AuthorView Author,
    int Helpful,
    int Joined,
    PostSnippet? Quote,
    IReadOnlyList<PhotoView>? Photos = null,
    PollView? Poll = null,
    long? ParentId = null,
    bool Mine = false,
    IReadOnlyList<ReactionType>? MyReactions = null,
    string? ThreadKey = null,
    bool Deleted = false,
    PetitionCard? Petition = null);

/// <summary>
/// A poll in a chat message. Tallies are null when the poll hides them (before the viewer has voted, unless the poll shows them).
/// <see cref="MyVotes"/> lists the option ids the signed-in viewer chose (empty when they haven't voted).
/// The UI draws radio buttons when <see cref="AllowMultiple"/> is false, checkboxes when it is true.
/// </summary>
public sealed record PollView(
    bool AllowMultiple,
    DateTimeOffset? ClosesAt,
    bool Closed,
    IReadOnlyList<PollOptionView> Options,
    int? TotalVotes,
    IReadOnlyList<long>? MyVotes = null);

public sealed record PollOptionView(long Id, string Text, int? Votes);

public sealed record UnitSummary(string Slug, string Title, string? Tower, int PostCount, int ReviewCount);

public sealed record PeopleSummary(IReadOnlyList<RoleCount> Roles, IReadOnlyList<OfficialKind> Officials);

public sealed record RoleCount(MembershipRole Role, int Count);

/// <summary>Site-wide flags the layout needs. The host fills this from configuration.</summary>
public sealed class SiteInfo
{
    /// <summary>True when the database holds made-up sample data; the layout shows a banner.</summary>
    public bool SampleData { get; init; }
}
