namespace HouseChat.Domain;

public sealed record ThreadTemplate(string Key, string Title, string Blurb);

/// <summary>
/// Projects get a fixed set of topic threads and properties get exactly one.
/// Users can't create threads: fixed topics are how discussion stays in one place.
/// </summary>
public static class ThreadCatalog
{
    public static readonly IReadOnlyList<ThreadTemplate> Project =
    [
        new("general", "General", "Anything about living here or buying in."),
        new("progress", "Construction and handover", "Site photos, slab updates, possession dates, delays."),
        new("deals", "Group deals", "Pool together for interiors, solar, modular kitchens, loans."),
        new("issues", "Issues and maintenance", "Leaks, lifts, water, security, society charges."),
        new("reviews", "Reviews", "One rated review per person. Edit it as your view changes."),
    ];

    public static readonly IReadOnlyList<ThreadTemplate> Property =
    [
        new("main", "Discussion", "Reviews, visits, questions and updates about this home."),
    ];

    public static IReadOnlyList<ThreadTemplate> For(PlaceKind kind) => kind == PlaceKind.Project ? Project : Property;
}
