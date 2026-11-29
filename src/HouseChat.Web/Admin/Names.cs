using System.Globalization;

namespace HouseChat.Web.Admin;

/// <summary>Readable display names from registry text. The registry's exact text is kept on the registration.</summary>
public static class Names
{
    private static readonly HashSet<string> KeepUpper = ["LLP", "LLC", "PMC", "PMAY", "VJ", "II", "III", "IV", "VI", "VII", "VIII", "IX", "XI", "XII"];

    /// <summary>"GOEL GANGA INDIA PVT LTD" → "Goel Ganga India Pvt Ltd"; mixed-case names are left as they are.</summary>
    public static string Nice(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = value.Trim();
        if (text.Any(char.IsLower)) return text;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => KeepUpper.Contains(w.Trim('.', ',', '(', ')')) ? w : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(w.ToLowerInvariant()));
        return string.Join(' ', words);
    }
}
