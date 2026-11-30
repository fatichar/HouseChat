using HouseChat.Domain;

namespace HouseChat.Ui.Services;

// Write-side services. Every method acts for the signed-in member (ICurrentUser) and checks server-side;
// ids passed in are never trusted beyond what is checked. Moderators get no extra powers here.

/// <summary>Your profile (section 3.2, screen 11).</summary>
public interface IProfileService
{
    /// <summary>The signed-in member, or null when signed out.</summary>
    Task<ProfileView?> GetAsync(CancellationToken ct = default);

    /// <summary>
    /// Sets the display name: trimmed, 1 to 40 characters, no control characters. Not unique. It is the Google name until
    /// edited; later sign-ins never overwrite an edited name.
    /// </summary>
    Task<WriteResult> SetDisplayNameAsync(string name, CancellationToken ct = default);

    /// <summary>"Your pages": every page you are a member of, plus home pages you claimed. Projects first, then homes.</summary>
    Task<IReadOnlyList<MyPage>> GetMyPagesAsync(CancellationToken ct = default);

    /// <summary>Your flat claims that are waiting for an owner to accept them (the home page itself stays hidden from you).</summary>
    Task<IReadOnlyList<MyPendingClaim>> GetMyPendingClaimsAsync(CancellationToken ct = default);
}

/// <summary>
/// Joining pages with a self-declared role (section 3.4).
/// <para>Claims: only an existing buyer (<see cref="MembershipRole.Buyer"/>) may give a flat, and only on a project. The first
/// claim of a flat creates its private home page; later claimants share it. The claimant also becomes a member of the home page
/// with the same role.</para>
/// <para>Leaving a project does not remove flat claims or home page memberships: the flat is still yours, and you can rejoin
/// without picking it again. Leaving the home page is separate and only stops you posting there. Changing your role on one
/// page does not change your role elsewhere. A tenant / resident may also give their flat: it is stored on their membership,
/// is not a claim, and never shown.</para>
/// </summary>
public interface IMembershipService
{
    Task<PlaceAccess> GetAccessAsync(long placeId, CancellationToken ct = default);

    /// <summary>The project's unit list for the join sheet's picker (empty when signed out or the project has none).</summary>
    Task<IReadOnlyList<UnitChoice>> GetUnitChoicesAsync(long projectId, CancellationToken ct = default);

    /// <summary>
    /// Join with a role, giving a flat when you are an existing buyer (a claim) or a tenant / resident (kept privately on your
    /// membership, no claim and no access to anyone's home page). The flat is a unit of that project, from <see cref="GetUnitChoicesAsync"/>.
    /// </summary>
    Task<WriteResult<JoinResult>> JoinAsync(long placeId, MembershipRole role, long? unitId = null, CancellationToken ct = default);

    /// <summary>
    /// Changes your role on a page. Give <paramref name="unitId"/> when the new role is existing buyer (claims it, with the home page,
    /// exactly as joining does) or tenant / resident (recorded privately). Switching away from tenant clears the tenant's flat;
    /// switching away from existing buyer keeps their claims.
    /// </summary>
    Task<WriteResult<JoinResult>> ChangeRoleAsync(long placeId, MembershipRole role, long? unitId = null, CancellationToken ct = default);

    Task<WriteResult> LeaveAsync(long placeId, CancellationToken ct = default);

    /// <summary>An existing buyer of the project gives (another) flat later, e.g. from the profile.</summary>
    Task<WriteResult<JoinResult>> AddUnitAsync(long projectId, long unitId, CancellationToken ct = default);

    /// <summary>Takes back your own pending claim on a flat. NotFound when you have no pending claim on it.</summary>
    Task<WriteResult> WithdrawClaimAsync(long unitId, CancellationToken ct = default);
}

/// <summary>The personal record of a home page. Claimants only: everyone else gets NotFound.</summary>
public interface IHomeService
{
    /// <summary>Null unless the signed-in member is a claimant of this page.</summary>
    Task<HomeRecord?> GetAsync(long placeId, CancellationToken ct = default);

    /// <summary>Makes the page public. Any claimant may; publishing again changes nothing.</summary>
    Task<WriteResult> PublishAsync(long placeId, CancellationToken ct = default);

    /// <summary>Makes it private again at any time; hides the page and everyone's posts on it until published.</summary>
    Task<WriteResult> UnpublishAsync(long placeId, CancellationToken ct = default);

    /// <summary>Sets the flat's facts; null or blank clears one. Config and floor also update the page header.</summary>
    Task<WriteResult> SetFactsAsync(long placeId, HomeFacts facts, CancellationToken ct = default);

    Task<WriteResult<HomeNoteView>> AddNoteAsync(long placeId, string body, CancellationToken ct = default);

    /// <summary>Only the note's author.</summary>
    Task<WriteResult> EditNoteAsync(long noteId, string body, CancellationToken ct = default);

    /// <summary>Only the note's author.</summary>
    Task<WriteResult> DeleteNoteAsync(long noteId, CancellationToken ct = default);

    /// <summary>JPEG or PNG up to 5 MB, location data removed, stored privately (up to 30 per page).</summary>
    Task<WriteResult<HomePhotoView>> AddPhotoAsync(long placeId, PhotoUpload photo, CancellationToken ct = default);

    /// <summary>Any claimant of the page may remove a photo.</summary>
    Task<WriteResult> DeletePhotoAsync(long photoId, CancellationToken ct = default);

    /// <summary>
    /// Pending claims on the flats you own (accepted claimants only; empty for anyone else): for one home page, or for all of
    /// yours when <paramref name="placeId"/> is null. Claims aren't verified, so an owner decides who else may join.
    /// </summary>
    Task<IReadOnlyList<ClaimRequest>> GetClaimRequestsAsync(long? placeId = null, CancellationToken ct = default);

    /// <summary>An owner accepts a pending claim: the person becomes an owner and joins the home page.</summary>
    Task<WriteResult> AcceptClaimAsync(long placeId, long userId, CancellationToken ct = default);

    /// <summary>An owner declines a pending claim. The person may ask again later.</summary>
    Task<WriteResult> DeclineClaimAsync(long placeId, long userId, CancellationToken ct = default);
}

/// <summary>
/// Taking part in a page's discussion. Needs a membership of the page, and the page must be published (a private home page
/// has its discussion closed: Forbidden). Each successful write publishes an <see cref="IPlaceEvents"/> event after commit.
/// </summary>
public interface IDiscussionService
{
    /// <summary>A message in a topic (project) or a tagged post (property). Body 1 to 2000 characters, up to 4 photos.</summary>
    Task<WriteResult<ChatMessage>> PostAsync(NewPost post, CancellationToken ct = default);

    /// <summary>Replies to a top-level message (one level only). The reply quotes its parent and lands in the same topic.</summary>
    Task<WriteResult<ChatMessage>> ReplyAsync(NewReply reply, CancellationToken ct = default);

    /// <summary>Creates the member's review of the page, or edits it (rating, text, edited_at) if they already have one.</summary>
    Task<WriteResult<ChatMessage>> SaveReviewAsync(NewReview review, CancellationToken ct = default);

    /// <summary>Edits the text of your own message (reviews: use <see cref="SaveReviewAsync"/> to change the rating).</summary>
    Task<WriteResult> EditAsync(long postId, string body, CancellationToken ct = default);

    /// <summary>Soft-deletes your own message.</summary>
    Task<WriteResult> DeleteAsync(long postId, CancellationToken ct = default);

    /// <summary>Toggles "Helpful" (any message) or "I'm in" (<see cref="ReactionType.Join"/>, group deals only).</summary>
    Task<WriteResult<ReactionState>> ToggleReactionAsync(long postId, ReactionType type, CancellationToken ct = default);

    /// <summary>Any member can start a poll.</summary>
    Task<WriteResult<ChatMessage>> CreatePollAsync(NewPoll poll, CancellationToken ct = default);

    /// <summary>Any member can vote; the choice replaces the member's earlier one.</summary>
    Task<WriteResult> VoteAsync(long postId, IReadOnlyCollection<long> optionIds, CancellationToken ct = default);
}
