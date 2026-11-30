using System.Globalization;
using HouseChat.Domain;
using HouseChat.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data;

/// <summary>One flat to put on a project's unit list. The flat number is for moderators only.</summary>
public sealed record UnitInput(string? Tower, string Flat, int? Floor = null, string? Config = null);

/// <summary>How many flats a bulk add created and how many it left alone (already listed, or repeated in the request).</summary>
public sealed record UnitAddResult(int Added, int Skipped);

/// <summary>
/// A per-tower generator: floors from..to, flats per floor, and a numbering pattern. <c>{floor}</c> is the floor number and
/// <c>{nn}</c> the flat's position on the floor as two digits, so <c>{floor}{nn}</c> gives 1201..1204 on floor 12.
/// </summary>
public sealed record UnitGenerator(string? Tower, int FloorFrom, int FloorTo, int FlatsPerFloor, string Pattern = UnitGenerator.DefaultPattern, string? Config = null)
{
    public const string DefaultPattern = "{floor}{nn}";
    public const int MaxUnits = 5000;

    /// <summary>What is wrong with the request, or null.</summary>
    public string? Validate()
    {
        if (FloorFrom < 0 || FloorTo < FloorFrom || FloorTo > 200) return "Floors must run from 0 up to at most 200, lowest first.";
        if (FlatsPerFloor is < 1 or > 99) return "Flats per floor must be between 1 and 99.";
        if (!Pattern.Contains("{nn}", StringComparison.Ordinal)) return "The numbering pattern needs {nn}, the flat's position on its floor.";
        if ((long)(FloorTo - FloorFrom + 1) * FlatsPerFloor > MaxUnits) return $"That would make more than {MaxUnits} flats in one go.";
        return null;
    }

    public IReadOnlyList<UnitInput> Generate()
    {
        if (Validate() is { } problem) throw new ArgumentException(problem);
        var units = new List<UnitInput>();
        for (var floor = FloorFrom; floor <= FloorTo; floor++)
        for (var n = 1; n <= FlatsPerFloor; n++)
        {
            var flat = Pattern
                .Replace("{floor}", floor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{nn}", n.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal);
            units.Add(new UnitInput(Tower, flat, floor, Config));
        }
        return units;
    }
}

/// <summary>The one way flats get onto a project's unit list (console generator, JSON import, seeder), idempotent by canonical key.</summary>
public static class UnitListing
{
    public static async Task<UnitAddResult> AddAsync(HouseChatDb db, long projectId, IEnumerable<UnitInput> units, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(units);
        var known = (await db.ProjectUnits.Where(u => u.ProjectId == projectId).Select(u => u.CanonicalKey).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        int added = 0, skipped = 0;
        foreach (var input in units)
        {
            ProjectUnit unit;
            try
            {
                unit = ProjectUnit.New(projectId, input.Tower, input.Flat, input.Floor, input.Config);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException($"Flat '{input.Flat}' (tower '{input.Tower}') can't be listed: {ex.Message}", ex);
            }
            if (!known.Add(unit.CanonicalKey))
            {
                skipped++;
                continue;
            }
            db.ProjectUnits.Add(unit);
            added++;
        }
        await db.SaveChangesAsync(ct);
        return new UnitAddResult(added, skipped);
    }
}
