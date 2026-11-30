using System.Globalization;
using HouseChat.Domain;
using HouseChat.Ui.Services;

namespace HouseChat.Ui;

/// <summary>Display helpers shared by the pages. Kept out of markup so web and MAUI format the same way.</summary>
public static class Fmt
{
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

    /// <summary>Launch market is Pune; chat day separators and times are shown in IST.</summary>
    public static readonly TimeSpan IndiaOffset = TimeSpan.FromMinutes(330);

    public static string PlaceUrl(string slug) => $"/p/{Uri.EscapeDataString(slug)}";

    public static string BuilderUrl(string slug) => $"/b/{Uri.EscapeDataString(slug)}";

    public static string TopicUrl(string slug, string topic) => $"{PlaceUrl(slug)}/t/{Uri.EscapeDataString(topic)}";

    public static string SectionUrl(string slug, string section) => $"{PlaceUrl(slug)}/{section}";

    public static string Day(DateOnly day, DateTimeOffset? now = null)
    {
        var today = DateOnly.FromDateTime((now ?? DateTimeOffset.UtcNow).ToOffset(IndiaOffset).DateTime);
        if (day == today) return "Today";
        if (day == today.AddDays(-1)) return "Yesterday";
        return day.ToString(day.Year == today.Year ? "d MMMM" : "d MMMM yyyy", India);
    }

    public static string Time(DateTimeOffset at) => at.ToOffset(IndiaOffset).ToString("h:mm tt", India).ToLowerInvariant();

    public static string Ago(DateTimeOffset at, DateTimeOffset? now = null)
    {
        var span = (now ?? DateTimeOffset.UtcNow) - at;
        if (span.TotalMinutes < 1) return "now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}m";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours}h";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays}d";
        return at.ToString(at.Year == (now ?? DateTimeOffset.UtcNow).Year ? "d MMM" : "d MMM yyyy", India);
    }

    public static string Month(DateOnly d) => d.ToString("MMM yyyy", India);

    public static string ShortMonth(DateOnly d) => d.ToString("MMM yy", India);

    public static string Date(DateTimeOffset d) => d.ToString("d MMM yyyy", India);

    public static string Count(int n) => n.ToString("N0", India);

    public static string Rating(double r) => r.ToString("0.0", CultureInfo.InvariantCulture);

    public static string Stars(int rating) => new string('★', Math.Clamp(rating, 0, 5)) + new string('☆', 5 - Math.Clamp(rating, 0, 5));

    public static string Status(PlaceStatus? s) => s switch
    {
        PlaceStatus.UnderConstruction => "Under construction",
        PlaceStatus.Ready => "Ready to move",
        PlaceStatus.Occupied => "Occupied",
        _ => "",
    };

    /// <summary>The badge next to an author's name: their relation to this place.</summary>
    public static string Role(MembershipRole role) => role switch
    {
        MembershipRole.Buyer => "Existing buyer",
        MembershipRole.Prospect => "Prospective buyer",
        MembershipRole.Tenant => "Tenant / resident",
        MembershipRole.BuilderRep => "Builder rep",
        MembershipRole.Finance => "Bank / finance",
        MembershipRole.Broker => "Broker",
        _ => role.ToString(),
    };

    public static string RolePlural(MembershipRole role, int n) => (role, n == 1) switch
    {
        (MembershipRole.Buyer, true) => "existing buyer",
        (MembershipRole.Buyer, false) => "existing buyers",
        (MembershipRole.Prospect, true) => "prospective buyer",
        (MembershipRole.Prospect, false) => "prospective buyers",
        (MembershipRole.Tenant, true) => "tenant / resident",
        (MembershipRole.Tenant, false) => "tenants / residents",
        (MembershipRole.BuilderRep, true) => "builder rep",
        (MembershipRole.BuilderRep, false) => "builder reps",
        (MembershipRole.Finance, _) => "bank / finance",
        (MembershipRole.Broker, true) => "broker",
        (MembershipRole.Broker, false) => "brokers",
        _ => role.ToString(),
    };

    public static string Official(OfficialKind kind) => kind == OfficialKind.Owner ? "Verified owner" : "Builder official";

    public static string Responds(OfficialKind kind) => kind == OfficialKind.Owner ? "Verified owner responds here" : "Builder responds here";

    public static string Kind(PostKind kind) => kind switch
    {
        PostKind.Review => "Review",
        PostKind.Question => "Question",
        PostKind.Update => "Update",
        PostKind.Deal => "Group deal",
        PostKind.Poll => "Poll",
        _ => "",
    };

    public static string Source(FactView f) => f.Source switch
    {
        PlaceSource.Rera => $"From MahaRERA, {Date(f.AsOf)}",
        PlaceSource.Sample => "Sample data",
        _ => $"Added by a member, {Date(f.AsOf)}",
    };

    public static string Initials(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => char.IsLetterOrDigit(w[0])).ToArray();
        return words.Length switch
        {
            0 => "?",
            1 => words[0][..1].ToUpperInvariant(),
            _ => string.Concat(words[0][..1], words[1][..1]).ToUpperInvariant(),
        };
    }

    /// <summary>A stable colour index (0..7) for avatars and covers. string.GetHashCode is randomised per process, so use FNV-1a.</summary>
    public static int Hue(string key)
    {
        unchecked
        {
            var h = 2166136261u;
            foreach (var c in key) h = (h ^ c) * 16777619u;
            return (int)(h % 8);
        }
    }
}
