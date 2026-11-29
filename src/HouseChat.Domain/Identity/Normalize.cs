using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HouseChat.Domain.Identity;

/// <summary>
/// Normalisation used to build canonical keys. Two spellings of the same place
/// must normalise to the same string, so changes here change identity: any
/// change needs a data migration that recomputes keys.
/// </summary>
public static partial class Normalize
{
    [GeneratedRegex(@"\b(the|by|at|in|of|and|phase|ph|society|chs|coop|housing|apartment|apartments|apt|apts|residency|residence|residences)\b")]
    private static partial Regex NameNoise();

    // Company forms and generic trade words: "Kolte-Patil Developers Ltd" and "Kolte Patil" are one builder.
    [GeneratedRegex(@"\b(the|and|pvt|private|ltd|limited|llp|inc|co|company|corp|corporation|developer|developers|builder|builders|buildcon|construction|constructions|realty|realtors|real|estate|properties|property|infra|infrastructure|projects|homes|group|enterprises)\b")]
    private static partial Regex BuilderNoise();

    [GeneratedRegex(@"\b(tower|wing|building|bldg|block|blk)\b")]
    private static partial Regex TowerNoise();

    [GeneratedRegex(@"\b(flat|unit|apt|apartment|no|number|villa|plot|house)\b")]
    private static partial Regex UnitNoise();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonAlnum();

    [GeneratedRegex(@"[^A-Z0-9]+")]
    private static partial Regex NonAlnumUpper();

    /// <summary>"The Riverstone Heights Phase-II CHS" → "riverstoneheightsii".</summary>
    public static string Name(string value)
    {
        var s = Fold(value).Replace("&", " and ", StringComparison.Ordinal);
        s = s.Replace("co-op", "coop", StringComparison.Ordinal);
        s = NameNoise().Replace(s, " ");
        return NonAlnum().Replace(s, "");
    }

    /// <summary>"Kolte-Patil Developers Pvt. Ltd." → "koltepatil". Falls back to the plain name if only filler words remain.</summary>
    public static string BuilderName(string value)
    {
        var folded = Fold(value).Replace("&", " and ", StringComparison.Ordinal);
        var s = NonAlnum().Replace(BuilderNoise().Replace(folded, " "), "");
        return s.Length > 0 ? s : NonAlnum().Replace(folded, "");
    }

    /// <summary>"Tower A", "Wing-A", "A wing", "Bldg A" → "a".</summary>
    public static string Tower(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var s = TowerNoise().Replace(Fold(value), " ");
        return NonAlnum().Replace(s, "");
    }

    /// <summary>"Flat 1203", "C-1203", "#1203" (tower C) → "1203".</summary>
    public static string Unit(string value, string? tower)
    {
        var u = NonAlnum().Replace(UnitNoise().Replace(Fold(value), " "), "");
        var t = Tower(tower);
        if (t.Length > 0 && u.Length > t.Length && u.StartsWith(t, StringComparison.Ordinal) && char.IsDigit(u[t.Length]))
            u = u[t.Length..];
        return u;
    }

    /// <summary>RERA numbers: case and separators ignored ("p52100031802" → "P52100031802").</summary>
    public static string Rera(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : NonAlnumUpper().Replace(value.ToUpperInvariant(), "");

    /// <summary>Lowercase, strip accents and apostrophes.</summary>
    private static string Fold(string value)
    {
        var decomposed = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is '\'' or '’' or '`') continue;
            sb.Append(c);
        }
        return sb.ToString();
    }
}
