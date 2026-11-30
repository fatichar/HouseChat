using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Domain.Identity;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

public sealed class FeedService(HouseChatDb db, ICurrentUser? me = null) : IFeedService
{
    /// <summary>Whose private home pages the lists may include: the signed-in member, read at the start of every public call.</summary>
    private long? Viewer { get; set; }

    private async Task LoadViewerAsync() => Viewer = me is null ? null : await me.GetUserIdAsync();

    /// <summary>Places a reader may see (excludes private home pages); every listing and count starts from this.</summary>
    private IQueryable<Place> Visible => db.Places.VisibleTo(db, Viewer);

    public const int PageSize = 20;
    private const double FuzzyThreshold = 0.3;

    public async Task<FeedPage> GetFeedAsync(FeedQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await LoadViewerAsync();
        var places = Visible.AsNoTracking().Where(p => p.MergedIntoId == null);

        var kind = query.Kind == FeedKind.Homes ? PlaceKind.Property : PlaceKind.Project;
        var ofKind = places.Where(p => p.Kind == kind);
        places = query.Status switch
        {
            StatusFilter.UnderConstruction => ofKind.Where(p => p.Status == PlaceStatus.UnderConstruction),
            StatusFilter.Ready => ofKind.Where(p => p.Status == PlaceStatus.Ready || p.Status == PlaceStatus.Occupied),
            _ => ofKind,
        };

        if (!string.IsNullOrWhiteSpace(query.City))
            places = places.Where(p => p.Locality!.City == query.City);

        if (!string.IsNullOrWhiteSpace(query.Locality))
            places = places.Where(p => p.Locality!.Slug == query.Locality);

        var search = query.Search?.Trim();
        var searching = !string.IsNullOrEmpty(search);
        if (searching)
        {
            var like = $"%{EscapeLike(search!)}%";
            var rera = Normalize.Rera(search);
            places = places.Where(p =>
                EF.Functions.ILike(p.Name, like, "\\")
                || p.Builders.Any(b => EF.Functions.ILike(b.Builder!.Name, like, "\\"))
                || (p.Parent != null && p.Parent.Builders.Any(b => EF.Functions.ILike(b.Builder!.Name, like, "\\")))
                || EF.Functions.ILike(p.Locality!.Name, like, "\\")
                || (rera.Length >= 6 && (p.ReraId == rera || p.Registrations.Any(r => r.ReraId == rera)))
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
            ProjectId = p.ParentId ?? p.Id,
            p.Status,
            p.PossessionDate,
            p.Verified,
            p.CreatedAt,
            // A home without photos borrows its project's first photo, as in the featured carousel.
            Photo = p.Photos.OrderBy(x => x.Sort).Select(x => x.Url).FirstOrDefault()
                    ?? (p.Parent != null ? p.Parent.Photos.OrderBy(x => x.Sort).Select(x => x.Url).FirstOrDefault() : null),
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
        var builderNames = await BuilderNamesAsync(items.Select(i => i.ProjectId), ct);
        var latestByPlace = latest.ToDictionary(l => l.PlaceId, l => new PostSnippet(handles.GetValueOrDefault(l.UserId, "someone"), Snip(l.Body), l.CreatedAt));

        var cards = items.Select(r => new PlaceCard(
            r.PublicSlug,
            r.Kind,
            r.Kind == PlaceKind.Property && r.ParentName is not null ? Place.UnitLabel(r.Tower, r.Floor, r.Config) : r.Name,
            r.ParentName,
            r.LocalityName,
            builderNames.GetValueOrDefault(r.ProjectId),
            r.Status,
            r.PossessionDate,
            r.Verified,
            r.Config,
            r.PostCount,
            r.MemberCount,
            r.Rating,
            r.ReviewCount,
            latestByPlace.GetValueOrDefault(r.Id),
            r.Photo)).ToList();

        var localities = await db.Localities.AsNoTracking()
            .Where(l => string.IsNullOrWhiteSpace(query.City) || l.City == query.City)
            .Select(l => new
            {
                l.Slug,
                l.Name,
                Places = Visible.Count(p => p.LocalityId == l.Id && p.Kind == kind && p.MergedIntoId == null),
            })
            .Where(l => l.Places > 0)
            .OrderByDescending(l => l.Places).ThenBy(l => l.Name)
            .ToListAsync(ct);

        // Builders matching the search are offered above the projects (first page only).
        List<BuilderMatch> builders = [];
        if (searching && page == 1)
        {
            var like = $"%{EscapeLike(search!)}%";
            builders = await db.Builders.AsNoTracking()
                .Where(b => b.MergedIntoId == null
                            && (EF.Functions.ILike(b.Name, like, "\\") || HouseChatDb.Similarity(b.Name, search!) > FuzzyThreshold))
                .Select(b => new
                {
                    b.Slug,
                    b.Name,
                    Projects = db.ProjectBuilders.Count(x => x.BuilderId == b.Id && Visible.Any(p => p.Id == x.PlaceId && p.MergedIntoId == null)),
                    Match = HouseChatDb.Similarity(b.Name, search!),
                })
                .Where(b => b.Projects > 0)
                .OrderByDescending(b => b.Match).ThenBy(b => b.Name)
                .Take(3)
                .Select(b => new BuilderMatch(b.Slug, b.Name, b.Projects))
                .ToListAsync(ct);
        }

        return new FeedPage(cards, hasMore, localities.Select(l => new LocalityLink(l.Slug, l.Name, l.Places)).ToList(), builders);
    }

    public async Task<IReadOnlyList<FeaturedItem>> GetFeaturedAsync(string? city = null, CancellationToken ct = default)
    {
        await LoadViewerAsync();
        var featured = Visible.AsNoTracking().Where(p => p.FeaturedRank != null && p.MergedIntoId == null);
        if (!string.IsNullOrWhiteSpace(city)) featured = featured.Where(p => p.Locality!.City == city);
        var rows = await featured
            .OrderBy(p => p.FeaturedRank).ThenBy(p => p.Id)
            .Take(12)
            .Select(p => new
            {
                p.PublicSlug,
                p.Kind,
                p.Name,
                p.Tower,
                p.Floor,
                p.Config,
                ParentName = p.Parent != null ? p.Parent.Name : null,
                LocalityName = p.Locality!.Name,
                ProjectId = p.ParentId ?? p.Id,
                p.Status,
                Possession = p.PossessionDate ?? (p.Parent != null ? p.Parent.PossessionDate : null),
                // A home without photos borrows its project's first photo.
                Photo = p.Photos.OrderBy(x => x.Sort).Select(x => x.Url).FirstOrDefault()
                        ?? (p.Parent != null ? p.Parent.Photos.OrderBy(x => x.Sort).Select(x => x.Url).FirstOrDefault() : null),
                PostCount = db.Posts.Count(x => x.PlaceId == p.Id && x.DeletedAt == null),
                Rating = db.Posts.Where(x => x.PlaceId == p.Id && x.Kind == PostKind.Review && x.ParentId == null && x.DeletedAt == null).Average(x => (double?)x.Rating),
            })
            .ToListAsync(ct);
        var builderNames = await BuilderNamesAsync(rows.Select(r => r.ProjectId), ct);
        return rows.Select(r => new FeaturedItem(
            r.PublicSlug,
            r.Kind,
            r.Kind == PlaceKind.Property && r.ParentName is not null ? Place.UnitLabel(r.Tower, r.Floor, r.Config) : r.Name,
            r.ParentName,
            r.LocalityName,
            builderNames.GetValueOrDefault(r.ProjectId),
            r.Status,
            r.Possession,
            r.Photo,
            r.PostCount,
            r.Rating)).ToList();
    }

    public async Task<IReadOnlyList<string>> GetCitiesAsync(CancellationToken ct = default)
    {
        await LoadViewerAsync();
        return await db.Localities.AsNoTracking()
            .Where(l => Visible.Any(p => p.LocalityId == l.Id && p.MergedIntoId == null))
            .Select(l => l.City).Distinct().OrderBy(c => c)
            .ToListAsync(ct);
    }

    /// <summary>"Sample Developers, Example Realty" per project id, lead builder first.</summary>
    private async Task<Dictionary<long, string>> BuilderNamesAsync(IEnumerable<long> projectIds, CancellationToken ct)
    {
        var ids = projectIds.Distinct().ToList();
        var links = await db.ProjectBuilders.AsNoTracking()
            .Where(x => ids.Contains(x.PlaceId))
            .OrderBy(x => x.Sort)
            .Select(x => new { x.PlaceId, x.Builder!.Name })
            .ToListAsync(ct);
        return links.GroupBy(x => x.PlaceId).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Name)));
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static string Snip(string body, int max = 140)
    {
        var oneLine = body.ReplaceLineEndings(" ");
        return oneLine.Length <= max ? oneLine : string.Concat(oneLine.AsSpan(0, max - 1).TrimEnd(), "…");
    }
}
