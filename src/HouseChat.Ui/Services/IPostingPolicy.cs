using HouseChat.Domain;

namespace HouseChat.Ui.Services;

/// <summary>
/// Who may do what where (section 3.5). A policy cell is looked up for a project: a row for that project wins over the global
/// row, and no row at all means <see cref="TopicAccess.Read"/>. The answer is cached; <see cref="Invalidate"/> (called when a
/// moderator saves the policy) makes a change apply at once. Posting policy is never about property pages, only project topics.
/// </summary>
public interface IPostingPolicy
{
    /// <summary>What <paramref name="role"/> may do in the topic (or the petition rows) of the project.</summary>
    ValueTask<TopicAccess> PermissionAsync(long projectId, string topicKey, MembershipRole role, CancellationToken ct = default);

    /// <summary>The role's permission in every topic of the project (not the petition rows), keyed by topic key.</summary>
    ValueTask<IReadOnlyDictionary<string, TopicAccess>> TopicsForAsync(long projectId, MembershipRole role, CancellationToken ct = default);

    /// <summary>Roles allowed to start a petition on the project.</summary>
    ValueTask<IReadOnlyList<MembershipRole>> PetitionStartersAsync(long projectId, CancellationToken ct = default);

    /// <summary>The most roles an organiser may let sign: the policy's sign roles, never builder rep, broker or bank / finance.</summary>
    ValueTask<IReadOnlyList<MembershipRole>> MaxSignRolesAsync(long projectId, CancellationToken ct = default);

    /// <summary>Forgets what was read so the next question reads the saved policy. Cheap; call it after every policy save.</summary>
    void Invalidate();
}
