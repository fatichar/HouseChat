namespace HouseChat.Domain;

public sealed record ThreadTemplate(string Key, string Title, string Blurb);

/// <summary>Keys of the fixed project topics, plus the two non-topic keys the posting policy also covers (section 3.5).</summary>
public static class TopicKeys
{
    public const string Owners = "owners";
    public const string HouseHunters = "house-hunters";
    public const string Progress = "progress";
    public const string Deals = "deals";
    public const string Issues = "issues";
    public const string Reviews = "reviews";
    public const string Residents = "residents";

    /// <summary>Policy rows that are not topics: who may start a petition, and the most roles an organiser may let sign.</summary>
    public const string PetitionStart = "petition.start";
    public const string PetitionSign = "petition.sign";
}

/// <summary>
/// Projects get a fixed set of topic threads and properties get exactly one.
/// Users can't create threads: fixed topics are how discussion stays in one place.
/// </summary>
public static class ThreadCatalog
{
    /// <summary>In display order. Residents exists for every project but is shown only once <see cref="Place.ResidentsOpen"/>.</summary>
    public static readonly IReadOnlyList<ThreadTemplate> Project =
    [
        new(TopicKeys.Owners, "Owners", "For people who own a flat here: possession, society, what to expect."),
        new(TopicKeys.HouseHunters, "House hunters", "Thinking of buying? Ask owners and residents. No offers or listings."),
        new(TopicKeys.Progress, "Construction and handover", "Site photos, slab updates, possession dates, delays."),
        new(TopicKeys.Deals, "Group deals", "Pool together for interiors, solar, modular kitchens, loans."),
        new(TopicKeys.Issues, "Issues and maintenance", "Leaks, lifts, water, security, society charges."),
        new(TopicKeys.Reviews, "Reviews", "One rated review per person. Edit it as your view changes."),
        new(TopicKeys.Residents, "Residents", "Daily life for owner-occupiers and tenants living here."),
    ];

    public static readonly IReadOnlyList<ThreadTemplate> Property =
    [
        new("main", "Discussion", "Reviews, visits, questions and updates about this home."),
    ];

    /// <summary>
    /// Topic keys that no longer exist, and where an old link to them goes. General was split into Owners and House hunters;
    /// a link can't know which half it meant, so /t/general lands on Owners.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Renamed = new Dictionary<string, string> { ["general"] = TopicKeys.Owners };

    public static IReadOnlyList<ThreadTemplate> For(PlaceKind kind) => kind == PlaceKind.Project ? Project : Property;
}
