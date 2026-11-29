namespace HouseChat.Domain.Identity;

/// <summary>
/// The anti-fragmentation rule: every place has exactly one canonical key and the
/// database holds it UNIQUE. A second submission of the same place resolves to the
/// same key and therefore lands on the existing page.
/// </summary>
public static class CanonicalKeys
{
    /// <summary>Registered projects are identified by RERA number; others by city + locality + name.</summary>
    public static string Project(string name, string city, string localitySlug, string? reraId)
    {
        var rera = Normalize.Rera(reraId);
        if (rera.Length > 0) return $"rera:{rera}";
        var n = Normalize.Name(name);
        if (n.Length == 0) throw new ArgumentException("Project name has no identifying characters.", nameof(name));
        return $"proj:{Normalize.Name(city)}:{localitySlug}:{n}";
    }

    /// <summary>A builder (developer / promoter), so the same company never gets two pages.</summary>
    public static string Builder(string name)
    {
        var n = Normalize.BuilderName(name);
        if (n.Length == 0) throw new ArgumentException("Builder name has no identifying characters.", nameof(name));
        return $"builder:{n}";
    }

    /// <summary>A flat inside a project: project + tower + flat number.</summary>
    public static string Unit(long projectId, string? tower, string unitNo)
    {
        var u = Normalize.Unit(unitNo, tower);
        if (u.Length == 0) throw new ArgumentException("Flat number has no identifying characters.", nameof(unitNo));
        return $"unit:{projectId}:{Normalize.Tower(tower)}:{u}";
    }

    /// <summary>An independent house or plot (later): city + locality + address.</summary>
    public static string Standalone(string address, string city, string localitySlug)
    {
        var a = Normalize.Name(address);
        if (a.Length == 0) throw new ArgumentException("Address has no identifying characters.", nameof(address));
        return $"addr:{Normalize.Name(city)}:{localitySlug}:{a}";
    }
}
