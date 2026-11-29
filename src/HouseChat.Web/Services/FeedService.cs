using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Domain.Identity;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

public sealed class FeedService(HouseChatDb db) : IFeedService
{
    public const int PageSize = 20;
    private const double FuzzyThreshold = 0.3;

    public async Task<FeedPage> GetFeedAsync(FeedQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var places = db.Places.AsNoTracking().Where(p => p.MergedIntoId == null);

        places = query.Filter switch
        {
            FeedFilter.Projects => places.Where(p => p.Kind == PlaceKind.Project),
            FeedFilter.Homes => places.Where(p => p.Kind == PlaceKind.Property),
            FeedFilter.UnderConstruction => places.Where(p => p.Kind == PlaceKind.Project && p.Status == PlaceStatus.UnderConstruction),
            _ => places,
        };

        if (!string.IsNullOrWhiteSpace(query.Locality))
            places = places.Where(p => p.Locality!.Slug == query.Locality);

        var search = query.Search?.Trim();
        var searching = !string.IsNullOrEmpty(search);
        if (searching)
        {
            // A flat's name contains its project's name, so searching projects alone keeps
            // results to one card per society unless the user asked for homes.
            if (query.Filter != FeedFilter.Homes) places = places.Where(p => p.Kind == PlaceKind.Project);
            var like = $"%{EscapeLike(search!)}%";
            var rera = Normalize.Rera(search);
            places = places.Where(p =>
                EF.Functions.ILike(p.Name, like, "\\")
                || (p.Builder != null && EF.Functions.ILike(p.Builder, like, "\\"))
                || EF.Functions.ILike(p.Locality!.Name, like, "\\")
                || (rera.Length >= 6 && p.ReraId == rera)
                || HouseChatDb.Similarity(p.Name, search!) > FuzzyThreshold);
        }

        var rows = places.Select(p => new
        {
            p.Id,
            p.PublicSlug,
            p.Kind,
            p.Name,
            p.Tower,
            p.Floor,
            p.Config,
            ParentName = p.Parent != null ? p.Parent.Name : null,
            LocalityName = p.Locality!.Name,
            p.Builder,
            p.Status,
            p.PossessionDate,
            p.Verified,
            p.CreatedAt,
            Match = searching ? HouseChatDb.Similarity(p.Name, search!) : 0,
            PostCount = db.Posts.Count(x => x.PlaceId == p.Id && x.DeletedAt == null),
            MemberCount = db.Memberships.Count(m => m.PlaceId == p.Id),
            Rating = db.Posts.Where(x => x.PlaceId == p.Id && x.Kind == PostKind.Review && x.ParentId == null && x.DeletedAt == null).Average(x => (double?)x.Rating),
            ReviewCount = db.Posts.Count(x => x.PlaceId == p.Id && x.Kind == PostKind.Review && x.ParentId == null && x.DeletedAt == null),
            LastPost = db.Posts.Where(x => x.PlaceId == p.Id && x.DeletedAt == null).Max(x => (DateTimeOffset?)x.CreatedAt),
        });

        // Active discussions first; pages nobody has posted on yet follow, newest first.
        var ordered = (searching ? rows.OrderByDescending(r => r.Match).ThenBy(r => r.LastPost == null) : rows.OrderBy(r => r.LastPost == null))
            .ThenByDescending(r => r.LastPost)
            .ThenByDescending(r => r.CreatedAt);

        var page = Math.Max(1, query.Page);
        var items = await ordered.ThenBy(r => r.Id).Skip((page - 1) * PageSize).Take(PageSize + 1).ToListAsync(ct);
        var hasMore = items.Count > PageSize;
        if (hasMore) items.RemoveAt(items.Count - 1);

        var ids = items.Select(i => i.Id).ToList();
        var latest = await db.Posts.AsNoTracking()
            .Where(x => ids.Contains(x.PlaceId) && x.DeletedAt == null && x.ParentId == null)
            .GroupBy(x => x.PlaceId)
            .Select(g => g.OrderByDescending(x => x.CreatedAt).Select(x => new { x.PlaceId, x.Body, x.CreatedAt, x.UserId }).First())
            .ToListAsync(ct);
        var userIds = latest.Select(l => l.UserId).Distinct().ToList();
        var handles = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Handle, ct);
        var latestByPlace = latest.ToDictionary(l => l.PlaceId, l => new PostSnippet(handles.GetValueOrDefault(l.UserId, "someone"), Snip(l.Body), l.CreatedAt));

        var cards = items.Select(r => new PlaceCard(
            r.PublicSlug,
            r.Kind,
            r.Kind == PlaceKind.Property && r.ParentName is not null ? Place.UnitLabel(r.Tower, r.Floor, r.Config) : r.Name,
            r.ParentName,
            r.LocalityName,
            r.Builder,
            r.Status,
            r.PossessionDate,
            r.Verified,
            r.Config,
            r.PostCount,
            r.MemberCount,
            r.Rating,
            r.ReviewCount,
            latestByPlace.GetValueOrDefault(r.Id))).ToList();

        var localities = await db.Localities.AsNoTracking()
            .Select(l => new
            {
                l.Slug,
                l.Name,
                Projects = db.Places.Count(p => p.LocalityId == l.Id && p.Kind == PlaceKind.Project && p.MergedIntoId == null),
            })
            .Where(l => l.Projects > 0)
            .OrderByDescending(l => l.Projects).ThenBy(l => l.Name)
            .ToListAsync(ct);

        return new FeedPage(cards, hasMore, localities.Select(l => new LocalityLink(l.Slug, l.Name, l.Projects)).ToList());
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static string Snip(string body, int max = 140)
    {
        var oneLine = body.ReplaceLineEndings(" ");
        return oneLine.Length <= max ? oneLine : string.Concat(oneLine.AsSpan(0, max - 1).TrimEnd(), "…");
    }
}
