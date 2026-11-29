using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace HouseChat.Domain.Identity;

public static partial class Slugs
{
    private const string SuffixAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonAlnum();

    public static string From(string value, int maxLength = 60)
    {
        var s = NonAlnum().Replace(value.ToLowerInvariant().Replace("'", "", StringComparison.Ordinal).Replace("’", "", StringComparison.Ordinal), "-").Trim('-');
        if (s.Length > maxLength) s = s[..maxLength].TrimEnd('-');
        return s.Length == 0 ? "place" : s;
    }

    /// <summary>
    /// Public slug for a flat. Built only from tower, floor and configuration plus a
    /// random suffix: it must never contain the flat number.
    /// </summary>
    public static string ForUnit(string projectSlug, string? tower, int? floor, string? config)
    {
        var parts = new List<string> { projectSlug };
        var t = Normalize.Tower(tower);
        if (t.Length > 0) parts.Add(t);
        if (floor is not null) parts.Add($"f{floor}");
        if (!string.IsNullOrWhiteSpace(config)) parts.Add(From(config, 12));
        parts.Add(RandomSuffix());
        return string.Join('-', parts);
    }

    public static string RandomSuffix(int length = 4)
    {
        Span<char> chars = stackalloc char[length];
        for (var i = 0; i < length; i++) chars[i] = SuffixAlphabet[RandomNumberGenerator.GetInt32(SuffixAlphabet.Length)];
        return new string(chars);
    }
}
