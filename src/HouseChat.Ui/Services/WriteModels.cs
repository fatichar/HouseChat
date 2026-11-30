using HouseChat.Domain;

namespace HouseChat.Ui.Services;

// Models and results for the write side (profile, membership, home page record, discussion).
// Like every model in this folder, none of them carries a flat number; the single deliberate
// exception is UnitChoice, the picker for the member's own flat.

public enum WriteStatus
{
    Ok,
    /// <summary>Nobody is signed in: send them to sign in.</summary>
    NotSignedIn,
    /// <summary>The page, message or record doesn't exist or isn't visible to this member.</summary>
    NotFound,
    /// <summary>A membership of the page is needed ("Join to take part").</summary>
    NotMember,
    /// <summary>Signed in and allowed to see it, but not allowed to do this (not your message, discussion closed while private).</summary>
    Forbidden,
    /// <summary>The input is wrong; <see cref="WriteResult.Error"/> says why in words fit to show.</summary>
    Invalid,
    /// <summary>Already done or raced by someone else (already a member, already claimed by you).</summary>
    Conflict,
}

/// <summary>Outcome of a write. <see cref="Error"/> is a short, user-facing sentence when the status isn't Ok.</summary>
public sealed record WriteResult(WriteStatus Status, string? Error = null)
{
    public bool Ok => Status == WriteStatus.Ok;
}

/// <summary>Outcome of a write that returns something.</summary>
public sealed record WriteResult<T>(WriteStatus Status, T? Value = default, string? Error = null)
{
    public bool Ok => Status == WriteStatus.Ok;
}

/// <summary>Builders for <see cref="WriteResult"/>.</summary>
public static class WriteResults
{
    public static readonly WriteResult Ok = new(WriteStatus.Ok);
    public static WriteResult Fail(WriteStatus status, string? error = null) => new(status, error);
    public static WriteResult<T> Success<T>(T value) => new(WriteStatus.Ok, value);
    public static WriteResult<T> Fail<T>(WriteStatus status, string? error = null) => new(status, default, error);
    public static WriteResult<T> Fail<T>(WriteResult failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return new(failed.Status, default, failed.Error);
    }
}

/// <summary>A photo to attach: JPEG or PNG up to 5 MB (location data is removed on save).</summary>
public sealed record PhotoUpload(Stream Content, string Caption = "");

public enum VoteResult { Recorded, NotFound, Closed, InvalidChoice, NotMember }

// ---------- Profile ----------

public sealed record ProfileView(string DisplayName, string Handle, bool IsModerator);

/// <summary>
/// One row of "Your pages". For a home page <see cref="IsHome"/> is true and <see cref="IsPublished"/> says whether it is
/// public yet (show "Private · Publish" when false). <see cref="Role"/> is null for a home page the member claimed but left.
/// <see cref="CanAddUnit"/>: an existing buyer on a project that lists flats and who hasn't given theirs yet.
/// </summary>
public sealed record MyPage(
    long PlaceId,
    string Slug,
    string Title,
    PlaceKind Kind,
    string? ParentTitle,
    MembershipRole? Role,
    bool IsHome,
    bool? IsPublished,
    bool CanAddUnit);

// ---------- Membership ----------

/// <summary>
/// What the signed-in viewer may do on a page, to choose between the composer and "Join to take part".
/// <see cref="CanPost"/> is true for a member of a published page. <see cref="IsClaimant"/> is true for someone who gave
/// the flat this home page belongs to (they see the Home record tab).
/// <para>On a project, <see cref="Topics"/> says what the viewer's role may do in each visible topic (section 3.5): Post shows the
/// full composer, Ask only "Ask a question", Read a line like "Owners and house hunters post here". It is null on a home page,
/// and for someone who isn't a member. <see cref="CanStartPetition"/> shows the "Start a petition" button.</para>
/// </summary>
public sealed record PlaceAccess(
    bool SignedIn,
    MembershipRole? Role,
    bool IsClaimant,
    bool IsPublished,
    bool CanPost,
    IReadOnlyDictionary<string, TopicAccess>? Topics = null,
    bool CanStartPetition = false)
{
    public static readonly PlaceAccess None = new(false, null, false, true, false);

    /// <summary>The viewer's permission in a topic: Post on a home page for a member, Read when it isn't known or they can't take part.</summary>
    public TopicAccess In(string? topicKey)
    {
        if (!CanPost) return TopicAccess.Read;
        if (Topics is null) return TopicAccess.Post;
        return topicKey is not null && Topics.TryGetValue(topicKey, out var p) ? p : TopicAccess.Read;
    }
}

/// <summary>
/// A flat on a project's unit list, for the join sheet's picker. This is the one model that carries a flat number, because the
/// buyer must pick theirs. It is only returned to signed-in members, carries no claim information about anyone else, and the
/// number must be used for picking only, never displayed on a page or put in a URL.
/// </summary>
public sealed record UnitChoice(long UnitId, string? Tower, string FlatNo, int? Floor, string? Config, bool Mine);

/// <summary>
/// The result of joining a page or adding a flat. When a flat was given, the UI shows the notice "Your home has its own page"
/// (<see cref="HomeSlug"/>, <see cref="HomePageCreated"/> true on the first claim of that flat, false when it joined an
/// existing page) with Open your home page / Publish now.
/// <para><see cref="ClaimPending"/>: the flat already has an owner on HouseChat, so the claim waits for one of them to accept it.
/// Then <see cref="HomeSlug"/> is null (no home page access yet) and the notice has no Open / Publish buttons.</para>
/// </summary>
public sealed record JoinResult(MembershipRole Role, bool ClaimedUnit, bool HomePageCreated, string? HomeSlug, bool HomePagePublished, bool ClaimPending = false);

/// <summary>
/// A claim waiting for an owner to accept it, as the requester sees it on /me. <see cref="FlatLabel"/> is the public
/// "Tower C · floor 12 · 3 BHK" label, never the flat number.
/// </summary>
public sealed record MyPendingClaim(long UnitId, long ProjectId, string ProjectSlug, string ProjectTitle, string FlatLabel, DateTimeOffset RequestedAt);

/// <summary>
/// Someone asking to be an owner of a flat, shown to its accepted claimants. Identified by (<see cref="PlaceId"/>, <see cref="UserId"/>)
/// of the home page. <see cref="Role"/> is how they are connected to the project; no flat number.
/// </summary>
public sealed record ClaimRequest(long PlaceId, string HomeTitle, string HomeSlug, long UserId, string DisplayName, MembershipRole Role, DateTimeOffset RequestedAt);

// ---------- Home page record ----------

public sealed record HomeFacts(string? Config, string? CarpetArea, string? Facing, int? Floor);

public sealed record HomeNoteView(long Id, string Body, string AuthorName, bool Mine, DateTimeOffset CreatedAt, bool Edited);

/// <summary>A private photo. <see cref="Url"/> is served only to claimants (signed-in, same cookie): use it as an img src.</summary>
/// <see cref="Mine"/>: the viewer added it, so they may remove it (a co-owner's photo is theirs).
public sealed record HomePhotoView(long Id, string Url, string Caption, DateTimeOffset CreatedAt, bool Mine = false);

/// <summary>
/// The personal record of a flat, visible to claimants only. <see cref="PublishedBy"/> is the display name of whoever
/// published it (null while private). <see cref="CoClaimants"/> counts the other people who gave the same flat.
/// </summary>
public sealed record HomeRecord(
    long PlaceId,
    string Slug,
    string Title,
    bool IsPublished,
    string? PublishedBy,
    DateTimeOffset? PublishedAt,
    int CoClaimants,
    HomeFacts Facts,
    IReadOnlyList<HomeNoteView> Notes,
    IReadOnlyList<HomePhotoView> Photos);

// ---------- Discussion ----------

/// <summary>
/// A top-level message. Project: <see cref="ThreadKey"/> is one of the topic keys and Kind is Comment or Question (any topic
/// except "reviews") or Deal (topic "deals"); where the member's role may only ask, Kind must be Question. Property: ThreadKey is ignored, Kind is Comment, Question or Update.
/// Reviews and polls have their own calls.
/// </summary>
public sealed record NewPost(long PlaceId, string? ThreadKey, PostKind Kind, string Body, IReadOnlyList<PhotoUpload>? Photos = null);

/// <summary>A reply, one level deep: <see cref="ParentId"/> must be a top-level message (use ChatMessage.ParentId ?? Id).</summary>
public sealed record NewReply(long ParentId, string Body, IReadOnlyList<PhotoUpload>? Photos = null);

/// <summary>A rating (1 to 5) and optional text. One per member per page: saving again edits it.</summary>
public sealed record NewReview(long PlaceId, int Rating, string Body, IReadOnlyList<PhotoUpload>? Photos = null);

/// <summary>A poll: 2 to 10 options. ThreadKey follows the same rules as <see cref="NewPost"/> (not "reviews").</summary>
public sealed record NewPoll(
    long PlaceId,
    string? ThreadKey,
    string Question,
    IReadOnlyList<string> Options,
    bool AllowMultiple = false,
    DateTimeOffset? ClosesAt = null,
    bool ShowResultsBeforeVote = false);

/// <summary>After toggling a reaction: whether it is now on for the member, and the new count.</summary>
public sealed record ReactionState(ReactionType Type, bool Active, int Count);
