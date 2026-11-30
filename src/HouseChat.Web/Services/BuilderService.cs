using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

/// <summary>Builder pages: the builder's projects and a summary of their record (ratings, delays).</summary>
public sealed class BuilderService(HouseChatDb db, ICurrentUser? me = null) : IBuilderService
{
    /// <summary>Whose private home pages the counts may include: the signed-in member, read at the start of the call.</summary>
    private long? Viewer { get; set; }

    public async Task<BuilderLookup> FindAsync(string slug, CancellationToken ct = default)
    {
        Viewer = me is null ? null : await me.GetUserIdAsync();
        var builder = await db.Builders.AsNoTracking().SingleOrDefaultAsync(b => b.Slug == slug, ct);
        if (builder is null) return BuilderLookup.Missing;
        if (builder.MergedIntoId is not null)
        {
            // Follow a merge chain (short in practice) to the surviving builder.
            var id = builder.MergedIntoId;
            for (var hop = 0; hop < 8 && id is not null; hop++)
            {
                var next = await db.Builders.Where(b => b.Id == id).Select(b => new { b.Slug, b.MergedIntoId }).SingleOrDefaultAsync(ct);
                if (next is null) return BuilderLookup.Missing;
                if (next.MergedIntoId is null) return new BuilderLookup(null, next.Slug);
                id = next.MergedIntoId;
            }
            return BuilderLookup.Missing;
        }

        var projects = await db.ProjectBuilders.AsNoTracking()
            .Where(x => x.BuilderId == builder.Id)
            .Join(db.Places.VisibleTo(db, Viewer).Where(p => p.MergedIntoId == null), x => x.PlaceId, p => p.Id, (x, p) => new { Link = x, Place = p })
            .Select(r => new
            {
                r.Place.Id,
                r.Place.PublicSlug,
                r.Place.Name,
                LocalityName = r.Place.Locality!.Name,
                r.Place.Locality.City,
                r.Place.Status,
                r.Place.PossessionDate,
                r.Link.Role,
                Lead = r.Link.Sort == 0,
                Revised = r.Place.Facts
                    .Where(f => f.Group == FactGroups.Construction && f.Key == FactGroups.RevisedCompletionKey)
                    .Select(f => f.Value).FirstOrDefault(),
                Photo = r.Place.Photos.OrderBy(x => x.Sort).Select(x => x.Url).FirstOrDefault(),
                // Posts on the project and on its flats.
                PostCount = db.Posts.Count(x => x.DeletedAt == null && (x.PlaceId == r.Place.Id || db.Places.VisibleTo(db, Viewer).Any(u => u.Id == x.PlaceId && u.ParentId == r.Place.Id))),
                Rating = db.Posts.Where(x => x.PlaceId == r.Place.Id && x.Kind == PostKind.Review && x.ParentId == null && x.DeletedAt == null).Average(x => (double?)x.Rating),
                Reviews = db.Posts.Count(x => x.PlaceId == r.Place.Id && x.Kind == PostKind.Review && x.ParentId == null && x.DeletedAt == null),
            })
            .ToListAsync(ct);

        var ordered = projects
            .OrderBy(p => p.Status == PlaceStatus.UnderConstruction ? 0 : 1)
            .ThenBy(p => p.PossessionDate ?? DateOnly.MaxValue)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Average of per-project averages, weighting each project equally rather than each reviewer.
        var rated = ordered.Where(p => p.Rating is not null).ToList();
        var detail = new BuilderDetail(
            builder.Slug,
            builder.Name,
            rated.Count == 0 ? null : rated.Average(p => p.Rating!.Value),
            ordered.Sum(p => p.Reviews),
            rated.Count,
            ordered.Sum(p => p.PostCount),
            ordered.Count(p => p.Revised is not null),
            ordered.Count(p => p.Status == PlaceStatus.UnderConstruction),
            ordered.Select(p => new BuilderProject(
                p.PublicSlug, p.Name, p.LocalityName, p.City, p.Status, p.PossessionDate, p.Revised,
                p.Role, p.Lead, p.Rating, p.PostCount, p.Photo)).ToList());
        return new BuilderLookup(detail, null);
    }
}
