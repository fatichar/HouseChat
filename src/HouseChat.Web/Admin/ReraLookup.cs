using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using HouseChat.Domain.Identity;

namespace HouseChat.Web.Admin;

/// <summary>What MahaRERA's public project search lists for one RERA number.</summary>
public sealed record ReraListing(string ReraId, string Name, string Promoter, string? Taluka, string? Pincode, string? DetailsUrl);

/// <summary>
/// Looks up a RERA number in MahaRERA's public project search (the list, which has no CAPTCHA) so the console
/// can pre-fill a registration. Polite by design: one request at a time, at least 3 s apart, answers cached
/// for a day. It never opens the CAPTCHA-protected detail pages, only links to them.
/// </summary>
public sealed partial class ReraLookup(HttpClient http)
{
    private const string SearchUrl =
        "https://maharera.maharashtra.gov.in/projects-search-result?project_location=&project_completion_date=&project_state=27&project_district=0&carpetAreas=&completionPercentages=&project_division=&op=&page=1&project_name=";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly ConcurrentDictionary<string, (ReraListing? Listing, DateTimeOffset At)> Cache = new();
    private static DateTimeOffset _last = DateTimeOffset.MinValue;

    /// <summary>The listing, or null if MahaRERA has no project with that number. Throws HttpRequestException if MahaRERA can't be reached.</summary>
    public async Task<ReraListing?> FindAsync(string reraId, CancellationToken ct = default)
    {
        var rera = Normalize.Rera(reraId);
        if (rera.Length < 6) return null;
        if (Cache.TryGetValue(rera, out var hit) && DateTimeOffset.UtcNow - hit.At < TimeSpan.FromDays(1)) return hit.Listing;

        await Gate.WaitAsync(ct);
        try
        {
            var wait = _last + TimeSpan.FromSeconds(3) - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            var html = await http.GetStringAsync(new Uri(SearchUrl + Uri.EscapeDataString(rera)), ct);
            _last = DateTimeOffset.UtcNow;
            var listing = Parse(html, rera);
            Cache[rera] = (listing, DateTimeOffset.UtcNow);
            return listing;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Reads the result card for <paramref name="rera"/> out of a search results page.</summary>
    public static ReraListing? Parse(string html, string rera)
    {
        var at = Regex.Match(html, @"#\s*" + Regex.Escape(rera) + @"\b");
        if (!at.Success) return null;
        var next = CardStart().Match(html, at.Index + at.Length);
        var card = html[at.Index..(next.Success ? next.Index : Math.Min(html.Length, at.Index + 6000))];
        var lines = Tags().Replace(card, "\n").Split('\n')
            .Select(s => WebUtility.HtmlDecode(s).Trim()).Where(s => s.Length > 0).ToList();
        var pincode = Pincode().Match(card);
        var url = DetailsLink().Match(card);
        return new ReraListing(
            rera,
            lines.ElementAtOrDefault(1) ?? "",
            lines.ElementAtOrDefault(2) ?? "",
            lines.ElementAtOrDefault(3)?.Replace("Find Route", "", StringComparison.Ordinal).Trim(),
            pincode.Success ? pincode.Groups[1].Value : null,
            url.Success ? url.Groups[1].Value : null);
    }

    [GeneratedRegex(@"#\s*P5\d{10,11}")]
    private static partial Regex CardStart();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"Pincode\s*</[^>]+>\s*(?:<[^>]+>\s*)*(\d{6})")]
    private static partial Regex Pincode();

    [GeneratedRegex(@"href=""(https://maharerait\.maharashtra\.gov\.in/public/project/view/\d+)""")]
    private static partial Regex DetailsLink();
}
