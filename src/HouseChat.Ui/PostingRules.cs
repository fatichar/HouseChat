using HouseChat.Domain;
using HouseChat.Ui.Services;

namespace HouseChat.Ui;

/// <summary>Reads the posting policy for display: who may post in a topic, for the line that replaces the composer.</summary>
public static class PostingRules
{
    /// <summary>"Only owners and builder reps post here", or null when every role may post in the topic.</summary>
    public static async Task<string?> PostersAsync(IPostingPolicy policy, long projectId, string topicKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var posters = new List<MembershipRole>();
        foreach (var role in PostingDefaults.Roles)
            if (await policy.PermissionAsync(projectId, topicKey, role, ct) == TopicAccess.Post) posters.Add(role);
        return posters.Count == PostingDefaults.Roles.Count ? null : Fmt.Posters(posters);
    }
}
