namespace HouseChat.Domain;

/// <summary>
/// The global posting policy as first shipped (section 3.5). The M25 migration inserts exactly these rows; moderators change them
/// in the console afterwards, so this is the starting point and the reference for tests, not what the app reads at run time.
/// </summary>
public static class PostingDefaults
{
    /// <summary>The columns of the policy grid, in order.</summary>
    public static readonly IReadOnlyList<MembershipRole> Roles =
        [MembershipRole.Buyer, MembershipRole.Tenant, MembershipRole.Prospect, MembershipRole.BuilderRep, MembershipRole.Broker, MembershipRole.Finance];

    /// <summary>The rows of the policy grid: the topics in display order, then the two petition rows.</summary>
    public static readonly IReadOnlyList<string> Keys =
    [
        TopicKeys.Owners, TopicKeys.HouseHunters, TopicKeys.Progress, TopicKeys.Deals, TopicKeys.Issues, TopicKeys.Reviews, TopicKeys.Residents,
        TopicKeys.PetitionStart, TopicKeys.PetitionSign,
    ];

    /// <summary>Roles that may never sign a petition, whatever the policy says.</summary>
    public static readonly IReadOnlyList<MembershipRole> NeverSign = [MembershipRole.BuilderRep, MembershipRole.Broker, MembershipRole.Finance];

    public static bool IsPetitionKey(string key) => key is TopicKeys.PetitionStart or TopicKeys.PetitionSign;

    /// <summary>Every cell of the default grid (54 rows, blanks explicit as Read).</summary>
    public static IReadOnlyList<(string Key, MembershipRole Role, TopicAccess Permission)> Global { get; } = Build();

    private static List<(string, MembershipRole, TopicAccess)> Build()
    {
        const TopicAccess P = TopicAccess.Post, A = TopicAccess.Ask;
        var b = MembershipRole.Buyer; var t = MembershipRole.Tenant; var p = MembershipRole.Prospect;
        var r = MembershipRole.BuilderRep;
        var posts = new Dictionary<string, (MembershipRole Role, TopicAccess Permission)[]>
        {
            [TopicKeys.Owners] = [(b, P)],
            [TopicKeys.HouseHunters] = [(b, P), (t, P), (p, P), (r, P), (MembershipRole.Broker, P), (MembershipRole.Finance, P)],
            [TopicKeys.Progress] = [(b, P), (p, A), (r, P)],
            [TopicKeys.Deals] = [(b, P), (t, P)],
            [TopicKeys.Issues] = [(b, P), (t, P), (r, P)],
            [TopicKeys.Reviews] = [(b, P), (t, P)],
            [TopicKeys.Residents] = [(b, P), (t, P), (r, P)],
            [TopicKeys.PetitionStart] = [(b, P)],
            [TopicKeys.PetitionSign] = [(b, P), (t, P), (p, P)],
        };
        var all = new List<(string, MembershipRole, TopicAccess)>();
        foreach (var key in Keys)
            foreach (var role in Roles)
                all.Add((key, role, posts[key].Where(x => x.Role == role).Select(x => x.Permission).DefaultIfEmpty(TopicAccess.Read).First()));
        return all;
    }
}
