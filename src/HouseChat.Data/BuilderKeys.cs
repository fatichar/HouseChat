using HouseChat.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data;

/// <summary>
/// Brings every builder's canonical key in line with <see cref="CanonicalKeys.Builder"/>.
/// The Builders migration had to compute keys in SQL, with simpler rules than the C# ones, so this runs
/// on start-up after migrations. Two builders that turn out to be the same company are left alone
/// (the UNIQUE key would reject one of them) and reported, for a moderator to merge.
/// </summary>
public static class BuilderKeys
{
    public sealed record RepairResult(int Fixed, IReadOnlyList<string> Clashes);

    public static async Task<RepairResult> RepairAsync(HouseChatDb db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var builders = await db.Builders.Where(b => b.MergedIntoId == null).ToListAsync(ct);
        var taken = builders.ToDictionary(b => b.CanonicalKey, b => b.Id);
        var clashes = new List<string>();
        var fixedCount = 0;
        foreach (var b in builders)
        {
            var key = CanonicalKeys.Builder(b.Name);
            if (key == b.CanonicalKey) continue;
            if (taken.TryGetValue(key, out var other) && other != b.Id)
            {
                clashes.Add(b.Name);
                continue;
            }
            taken.Remove(b.CanonicalKey);
            taken[key] = b.Id;
            b.CanonicalKey = key;
            fixedCount++;
        }
        if (fixedCount > 0) await db.SaveChangesAsync(ct);
        return new RepairResult(fixedCount, clashes);
    }
}
