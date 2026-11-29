using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

public sealed class PlaceDirectory(HouseChatDb db) : IPlaceDirectory
{
    public async Task<DirectoryStats> GetStatsAsync(CancellationToken ct = default)
    {
        var live = db.Places.Where(p => p.MergedIntoId == null);
        return new DirectoryStats(
            await db.Localities.CountAsync(ct),
            await live.CountAsync(p => p.Kind == PlaceKind.Project, ct),
            await live.CountAsync(p => p.Kind == PlaceKind.Property, ct),
            await db.Posts.CountAsync(p => p.DeletedAt == null, ct));
    }
}
