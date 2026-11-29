namespace HouseChat.Domain;

/// <summary>Detail groups shown as collapsed sections, in this order. Facts in other groups follow them.</summary>
public static class FactGroups
{
    public const string Overview = "Overview";
    public const string Construction = "Construction";
    public const string Legal = "Legal";
    public const string Amenities = "Amenities";
    /// <summary>Property pages: rooms, area, facing.</summary>
    public const string Home = "Home";

    /// <summary>Construction fact shown as "% built" in the project header.</summary>
    public const string WorkDoneKey = "Work done";

    /// <summary>Construction fact present when RERA shows a revised (later) completion date: the project is delayed.</summary>
    public const string RevisedCompletionKey = "Revised completion";

    public static readonly IReadOnlyList<string> Order = [Home, Overview, Construction, Legal, Amenities];

    public static int Rank(string group)
    {
        for (var i = 0; i < Order.Count; i++)
            if (string.Equals(Order[i], group, StringComparison.OrdinalIgnoreCase)) return i;
        return Order.Count;
    }
}
