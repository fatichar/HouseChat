using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

public sealed class PlaceService(HouseChatDb db, ICurrentUser? me = null) : IPlaceService
{
    public const int PostLimit = 50;
    public const int ChatLimit = 100;

    /// <summary>Whose private home pages may be opened: the signed-in member, read at the start of every public call.</summary>
    private long? Viewer { get; set; }

    private async Task LoadViewerAsync() => Viewer = me is null ? null : await me.GetUserIdAsync();

    /// <summary>Places a reader may see; a private home page is "not found" to everyone else.</summary>
    private IQueryable<Place> Visible => db.Places.VisibleTo(db, Viewer);

    private Task<bool> IsVisibleAsync(long placeId, CancellationToken ct) => Visible.AnyAsync(p => p.Id == placeId, ct);

    public async Task<PlaceLookup> FindAsync(string slug, CancellationToken ct = default)
    {
        await LoadViewerAsync();
        var place = await Visible.AsNoTracking()
            .Include(p => p.Locality)
            .Include(p => p.Parent)
            .Include(p => p.Facts)
            .Include(p => p.Threads)
            .Include(p => p.Photos)
            .Include(p => p.Builders).ThenInclude(b => b.Builder)
            .Include(p => p.Registrations)
            .Include(p => p.Parent).ThenInclude(p => p!.Registrations)
            .Include(p => p.Parent).ThenInclude(p => p!.Builders).ThenInclude(b => b.Builder)
            .AsSplitQuery()
            .SingleOrDefaultAsync(p => p.PublicSlug == slug, ct);

        if (place is null)
        {
            var aliasOf = await db.PlaceAliases.Where(a => a.Slug == slug).Select(a => (long?)a.PlaceId).SingleOrDefaultAsync(ct);
            return aliasOf is null ? PlaceLookup.Missing : await RedirectToSurvivorAsync(aliasOf.Value, ct);
        }
        if (place.MergedIntoId is { } into) return await RedirectToSurvivorAsync(into, ct);

        var live = db.Posts.Where(x => x.PlaceId == place.Id && x.DeletedAt == null);
        var reviews = live.Where(x => x.Kind == PostKind.Review && x.ParentId == null);
        // Residents exists for every project but stays out of sight (and out of the counts) until it opens.
        var hiddenThreads = place.Threads.Where(t => t.Key == TopicKeys.Residents && !place.ResidentsOpen).Select(t => t.Id).ToList();
        var perThread = await live.Where(x => !hiddenThreads.Contains(x.ThreadId)).GroupBy(x => x.ThreadId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var rating = await reviews.AverageAsync(x => (double?)x.Rating, ct);
        var reviewCount = await reviews.CountAsync(ct);
        var members = await db.Memberships.CountAsync(m => m.PlaceId == place.Id, ct);
        var units = place.Kind == PlaceKind.Project
            ? await Visible.CountAsync(p => p.ParentId == place.Id && p.MergedIntoId == null, ct)
            : 0;
        var officials = await VerifiedOfficialsAsync(place.Id, ct);

        var facts = place.Facts
            .OrderBy(f => f.Id)
            .GroupBy(f => f.Group)
            .OrderBy(g => FactGroups.Rank(g.Key))
            .Select(g => new FactGroup(g.Key, g.Select(ToView).ToList()))
            .ToList();
        var workDone = place.Facts
            .Where(f => f.Group == FactGroups.Construction && f.Key == FactGroups.WorkDoneKey)
            .OrderBy(f => f.Source == PlaceSource.Rera ? 0 : 1)
            .Select(ToView)
            .FirstOrDefault();

        var latest = await live
            .Where(x => !hiddenThreads.Contains(x.ThreadId))
            .GroupBy(x => x.ThreadId)
            .Select(g => g.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Select(x => new { x.ThreadId, x.Body, x.CreatedAt, x.UserId }).First())
            .ToListAsync(ct);
        var latestUsers = latest.Select(l => l.UserId).Distinct().ToList();
        var latestHandles = await db.Users.Where(u => latestUsers.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Handle, ct);
        var latestByThread = latest.ToDictionary(l => l.ThreadId, l => new PostSnippet(latestHandles.GetValueOrDefault(l.UserId, "someone"), Snip(l.Body), l.CreatedAt));

        var threads = place.Threads.Where(t => !hiddenThreads.Contains(t.Id)).OrderBy(t => t.Sort)
            .Select(t => new ThreadSummary(t.Key, t.Title, t.Blurb, perThread.GetValueOrDefault(t.Id), latestByThread.GetValueOrDefault(t.Id)))
            .ToList();

        // A flat's builders are its project's.
        var builders = (place.Parent?.Builders ?? place.Builders)
            .OrderBy(b => b.Sort)
            .Select(b => new BuilderRef(b.Builder!.Slug, b.Builder.Name, b.Role))
            .ToList();

        var detail = new PlaceDetail(
            place.Id,
            place.PublicSlug,
            place.Kind,
            place.DisplayName,
            place.Parent is { } parent ? new PlaceRef(parent.PublicSlug, parent.Name) : null,
            place.Locality!.Name,
            place.Locality.Slug,
            place.Locality.City,
            builders.Count == 0 ? null : string.Join(", ", builders.Select(b => b.Name)),
            place.Status,
            place.PossessionDate ?? place.Parent?.PossessionDate,
            place.ReraId ?? place.Parent?.ReraId,
            place.Verified || (place.Parent?.Verified ?? false),
            place.Source,
            place.Config,
            workDone,
            rating,
            reviewCount,
            members,
            perThread.Values.Sum(),
            units,
            facts,
            threads,
            officials,
            place.Photos.OrderBy(x => x.Sort).ThenBy(x => x.Id).Select(x => new PhotoView(x.Url, x.Caption, x.Source)).ToList(),
            builders,
            (place.Parent?.Registrations ?? place.Registrations)
                .OrderBy(r => r.Sort).ThenBy(r => r.Id)
                .Select(r => new RegistrationView(r.ReraId, r.RegisteredName, r.Promoter, r.SourceUrl))
                .ToList(),
            place.IsPublished);
        return new PlaceLookup(detail, null);
    }

    public async Task<IReadOnlyList<PostView>> GetPostsAsync(long placeId, string? threadKey = null, PostKind? kind = null, CancellationToken ct = default)
    {
        await LoadViewerAsync();
        if (!await IsVisibleAsync(placeId, ct)) return [];
        var threads = await db.Threads.Where(t => t.PlaceId == placeId).ToDictionaryAsync(t => t.Id, t => t.Key, ct);
        var hidden = await HiddenThreadAsync(placeId, ct);
        var top = db.Posts.AsNoTracking().Where(p => p.PlaceId == placeId && p.ParentId == null && p.DeletedAt == null && p.ThreadId != hidden);
        if (threadKey is not null)
        {
            var threadId = threads.FirstOrDefault(t => t.Value == threadKey).Key;
            if (threadId == 0) return [];
            top = top.Where(p => p.ThreadId == threadId);
        }
        if (kind is not null) top = top.Where(p => p.Kind == kind);

        var roots = await top.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id).Take(PostLimit).ToListAsync(ct);
        var rootIds = roots.Select(r => r.Id).ToList();
        var replies = await db.Posts.AsNoTracking()
            .Where(p => p.ParentId != null && rootIds.Contains(p.ParentId.Value) && p.DeletedAt == null)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .ToListAsync(ct);

        var ctx = await LoadContextAsync(placeId, roots.Concat(replies).ToList(), ct);

        PostView View(Post p, IReadOnlyList<PostView> children) => new(
            p.Id, p.Kind, threads.GetValueOrDefault(p.ThreadId), p.Body, p.Rating, p.CreatedAt, p.EditedAt is not null,
            ctx.Author(p.UserId), ctx.Count(p.Id, ReactionType.Helpful), ctx.Count(p.Id, ReactionType.Join), children, ctx.PhotosOf(p.Id));

        var repliesByParent = replies.GroupBy(r => r.ParentId!.Value).ToDictionary(g => g.Key, g => g.Select(r => View(r, [])).ToList());
        return roots.Select(r => View(r, repliesByParent.GetValueOrDefault(r.Id) ?? [])).ToList();
    }

    public async Task<IReadOnlyList<ChatMessage>> GetChatAsync(long placeId, string threadKey, CancellationToken ct = default)
    {
        await LoadViewerAsync();
        if (!await IsVisibleAsync(placeId, ct)) return [];
        var threadId = await db.Threads.Where(t => t.PlaceId == placeId && t.Key == threadKey).Select(t => (long?)t.Id).SingleOrDefaultAsync(ct);
        if (threadId is null || threadId == await HiddenThreadAsync(placeId, ct)) return [];

        // Deleted messages stay as placeholders, as they do in an open chat, so replies keep their context.
        var newest = await db.Posts.AsNoTracking()
            .Where(p => p.ThreadId == threadId)
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Take(ChatLimit)
            .ToListAsync(ct);
        newest.Reverse();
        return await ToMessagesAsync(placeId, newest, ct);
    }

    public async Task<ChatMessage?> GetMessageAsync(long placeId, long postId, CancellationToken ct = default)
    {
        await LoadViewerAsync();
        if (!await IsVisibleAsync(placeId, ct)) return null;
        var post = await db.Posts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == postId && p.PlaceId == placeId && p.DeletedAt == null, ct);
        if (post is null || post.ThreadId == await HiddenThreadAsync(placeId, ct)) return null;
        return (await ToMessagesAsync(placeId, [post], ct))[0];
    }

    /// <summary>The Residents thread while it is still closed (the project isn't ready to move and no moderator turned it on), else 0 (matches nothing).</summary>
    private async Task<long> HiddenThreadAsync(long placeId, CancellationToken ct) =>
        await db.Threads.Where(t => t.PlaceId == placeId && t.Key == TopicKeys.Residents
                && !db.Places.Any(p => p.Id == placeId && (p.ResidentsEnabled || p.Status == PlaceStatus.Ready || p.Status == PlaceStatus.Occupied)))
            .Select(t => t.Id).SingleOrDefaultAsync(ct);

    private async Task<List<ChatMessage>> ToMessagesAsync(long placeId, List<Post> newest, CancellationToken ct)
    {
        // Quotes: the post each reply answers. It may be older than the window, so fetch what's missing.
        var byId = newest.ToDictionary(p => p.Id);
        var missing = newest.Where(p => p.ParentId is { } pid && !byId.ContainsKey(pid)).Select(p => p.ParentId!.Value).Distinct().ToList();
        var parents = missing.Count == 0 ? [] : await db.Posts.AsNoTracking().Where(p => missing.Contains(p.Id)).ToListAsync(ct);
        foreach (var p in parents) byId.TryAdd(p.Id, p);

        var ctx = await LoadContextAsync(placeId, [.. newest, .. parents], ct);
        PostSnippet? Quote(Post p) => p.ParentId is { } pid && byId.TryGetValue(pid, out var parent)
            ? new PostSnippet(ctx.Author(parent.UserId).Handle, parent.DeletedAt is null ? Snip(parent.Body, 90) : "Deleted message", parent.CreatedAt)
            : null;
        var polls = await LoadPollsAsync(newest.Where(p => p.Kind == PostKind.Poll && p.DeletedAt == null).Select(p => p.Id).ToList(), DateTimeOffset.UtcNow, ct);
        var threadKeys = await db.Threads.AsNoTracking().Where(t => t.PlaceId == placeId).ToDictionaryAsync(t => t.Id, t => t.Key, ct);
        var cards = await LoadPetitionCardsAsync(newest.Where(p => p.Kind == PostKind.Petition && p.DeletedAt == null).Select(p => p.Id).ToList(), ct);

        return newest.Select(p => p.DeletedAt is not null
            ? new ChatMessage(
                p.Id, p.Kind, "", null, p.CreatedAt, false, ctx.Author(p.UserId), 0, 0, null, [], null, p.ParentId,
                Viewer is { } dv && p.UserId == dv, [], // still yours: it stays on your side of the chat
                threadKeys.GetValueOrDefault(p.ThreadId), Deleted: true)
            : new ChatMessage(
                p.Id, p.Kind, p.Body, p.Rating, p.CreatedAt, p.EditedAt is not null, ctx.Author(p.UserId),
                ctx.Count(p.Id, ReactionType.Helpful), ctx.Count(p.Id, ReactionType.Join), Quote(p), ctx.PhotosOf(p.Id),
                polls.GetValueOrDefault(p.Id), p.ParentId, Viewer is { } v && p.UserId == v, ctx.MineOf(p.Id),
                threadKeys.GetValueOrDefault(p.ThreadId), Petition: cards.GetValueOrDefault(p.Id))).ToList();
    }

    /// <summary>Live counts for the petition cards among some messages, keyed by the card's post id. An open petition past its closing date shows as closed.</summary>
    private async Task<Dictionary<long, PetitionCard>> LoadPetitionCardsAsync(List<long> postIds, CancellationToken ct)
    {
        if (postIds.Count == 0) return [];
        var now = DateTimeOffset.UtcNow;
        var viewer = Viewer;
        var rows = await db.Petitions.AsNoTracking().Where(x => postIds.Contains(x.PostId) && x.Status != PetitionStatus.Removed)
            .Select(x => new { x.PostId, x.Id, x.Title, x.AddressedTo, x.Status, x.Outcome, x.ClosesAt, x.AllowedRoles,
                Signed = db.PetitionSignatures.Count(s => s.PetitionId == x.Id && s.WithdrawnAt == null),
                Mine = viewer != null && db.PetitionSignatures.Any(s => s.PetitionId == x.Id && s.UserId == viewer && s.WithdrawnAt == null) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.PostId, r => new PetitionCard(
            r.Id, r.Title, r.AddressedTo, r.Status == PetitionStatus.Open && r.ClosesAt is { } c && c <= now ? PetitionStatus.Closed : r.Status, r.Outcome, r.ClosesAt, r.Signed,
            r.AllowedRoles, r.Mine));
    }

    /// <summary>
    /// Polls for a set of messages, keyed by post id. Tallies are left out (null) until the poll shows them:
    /// when it shows results before voting, or once it has closed.
    /// </summary>
    private async Task<Dictionary<long, PollView>> LoadPollsAsync(List<long> postIds, DateTimeOffset now, CancellationToken ct)
    {
        if (postIds.Count == 0) return [];
        var polls = await db.Polls.AsNoTracking().Where(p => postIds.Contains(p.PostId))
            .Include(p => p.Options)
            .ToListAsync(ct);
        var optionIds = polls.SelectMany(p => p.Options).Select(o => o.Id).ToList();
        var votes = optionIds.Count == 0
            ? new Dictionary<long, int>()
            : await db.PollVotes.AsNoTracking().Where(v => optionIds.Contains(v.OptionId))
                .GroupBy(v => v.OptionId)
                .Select(g => new { OptionId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.OptionId, x => x.Count, ct);

        var mine = Viewer is { } uid && optionIds.Count > 0
            ? (await db.PollVotes.AsNoTracking().Where(v => v.UserId == uid && postIds.Contains(v.PollId)).Select(v => new { v.PollId, v.OptionId }).ToListAsync(ct))
                .GroupBy(v => v.PollId).ToDictionary(g => g.Key, g => g.Select(v => v.OptionId).ToList())
            : [];

        return polls.ToDictionary(p => p.PostId, p =>
        {
            var closed = p.ClosesAt is { } closes && closes <= now;
            var myVotes = mine.GetValueOrDefault(p.PostId) ?? [];
            var show = closed || p.ShowResultsBeforeVote || myVotes.Count > 0;
            var options = p.Options.OrderBy(o => o.Sort).ThenBy(o => o.Id)
                .Select(o => new PollOptionView(o.Id, o.Text, show ? votes.GetValueOrDefault(o.Id) : null))
                .ToList();
            return new PollView(p.AllowMultiple, p.ClosesAt, closed, options, show ? options.Sum(o => o.Votes ?? 0) : null, myVotes);
        });
    }

    public async Task<IReadOnlyList<UnitSummary>> GetUnitsAsync(long projectId, CancellationToken ct = default)
    {
        await LoadViewerAsync();
        var rows = await Visible.AsNoTracking()
            .Where(p => p.ParentId == projectId && p.MergedIntoId == null)
            .Select(p => new
            {
                p.PublicSlug,
                p.Tower,
                p.Floor,
                p.Config,
                Posts = db.Posts.Count(x => x.PlaceId == p.Id && x.DeletedAt == null),
                Reviews = db.Posts.Count(x => x.PlaceId == p.Id && x.Kind == PostKind.Review && x.ParentId == null && x.DeletedAt == null),
            })
            .ToListAsync(ct);
        return rows
            .OrderBy(r => r.Tower ?? "", StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Floor ?? int.MaxValue).ThenBy(r => r.PublicSlug, StringComparer.Ordinal)
            .Select(r => new UnitSummary(r.PublicSlug, Place.UnitLabel(r.Tower, r.Floor, r.Config), r.Tower, r.Posts, r.Reviews))
            .ToList();
    }

    public async Task<PeopleSummary> GetPeopleAsync(long placeId, CancellationToken ct = default)
    {
        await LoadViewerAsync();
        if (!await IsVisibleAsync(placeId, ct)) return new PeopleSummary([], []);
        var roles = await db.Memberships.Where(m => m.PlaceId == placeId)
            .GroupBy(m => m.Role)
            .Select(g => new RoleCount(g.Key, g.Count()))
            .ToListAsync(ct);
        return new PeopleSummary(roles.OrderByDescending(r => r.Count).ThenBy(r => r.Role).ToList(), await VerifiedOfficialsAsync(placeId, ct));
    }

    private async Task<List<OfficialKind>> VerifiedOfficialsAsync(long placeId, CancellationToken ct) =>
        await db.PlaceOfficials.Where(o => o.PlaceId == placeId && o.Status == OfficialStatus.Verified)
            .Select(o => o.Kind).Distinct().ToListAsync(ct);

    /// <summary>Follows merged_into_id (a merge chain is at most a few hops) to the live page.</summary>
    private async Task<PlaceLookup> RedirectToSurvivorAsync(long placeId, CancellationToken ct)
    {
        for (var hop = 0; hop < 8; hop++)
        {
            var p = await Visible.Where(x => x.Id == placeId).Select(x => new { x.PublicSlug, x.MergedIntoId }).SingleOrDefaultAsync(ct);
            if (p is null) return PlaceLookup.Missing;
            if (p.MergedIntoId is null) return new PlaceLookup(null, p.PublicSlug);
            placeId = p.MergedIntoId.Value;
        }
        return PlaceLookup.Missing;
    }

    private sealed record PostContext(
        Dictionary<long, User> Users,
        Dictionary<long, MembershipRole> Roles,
        Dictionary<long, OfficialKind> Officials,
        Dictionary<(long PostId, ReactionType Type), int> Reactions,
        ILookup<long, PhotoView> Photos,
        ILookup<long, ReactionType> Mine)
    {
        public List<ReactionType> MineOf(long postId) => Mine[postId].ToList();

        public List<PhotoView> PhotosOf(long postId) => Photos[postId].ToList();

        public AuthorView Author(long userId) => Users.TryGetValue(userId, out var u)
            ? new AuthorView(u.DisplayName, u.Handle, Roles.TryGetValue(userId, out var r) ? r : null, Officials.TryGetValue(userId, out var o) ? o : null)
            : new AuthorView("Former member", "former", null, null);

        public int Count(long postId, ReactionType type) => Reactions.GetValueOrDefault((postId, type));
    }

    /// <summary>Authors (with their role and official badge on this place) and reaction counts for a set of posts.</summary>
    private async Task<PostContext> LoadContextAsync(long placeId, List<Post> posts, CancellationToken ct)
    {
        var postIds = posts.Select(p => p.Id).ToList();
        var userIds = posts.Select(p => p.UserId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var roles = await db.Memberships.Where(m => m.PlaceId == placeId && userIds.Contains(m.UserId))
            .ToDictionaryAsync(m => m.UserId, m => m.Role, ct);
        var officials = await db.PlaceOfficials
            .Where(o => o.PlaceId == placeId && o.Status == OfficialStatus.Verified && userIds.Contains(o.UserId))
            .Select(o => new { o.UserId, o.Kind })
            .ToListAsync(ct);
        var reactions = await db.Reactions.Where(r => postIds.Contains(r.PostId))
            .GroupBy(r => new { r.PostId, r.Type })
            .Select(g => new { g.Key.PostId, g.Key.Type, Count = g.Count() })
            .ToListAsync(ct);
        var myReactions = Viewer is { } uid
            ? await db.Reactions.AsNoTracking().Where(r => r.UserId == uid && postIds.Contains(r.PostId)).Select(r => new { r.PostId, r.Type }).ToListAsync(ct)
            : [];
        var photos = await db.PostPhotos.AsNoTracking().Where(x => postIds.Contains(x.PostId))
            .OrderBy(x => x.Sort).ThenBy(x => x.Id)
            .Select(x => new { x.PostId, x.Url, x.Caption })
            .ToListAsync(ct);
        return new PostContext(
            users,
            roles,
            officials.GroupBy(o => o.UserId).ToDictionary(g => g.Key, g => g.First().Kind),
            reactions.ToDictionary(r => (r.PostId, r.Type), r => r.Count),
            photos.ToLookup(x => x.PostId, x => new PhotoView(x.Url, x.Caption, PlaceSource.User)),
            myReactions.ToLookup(r => r.PostId, r => r.Type));
    }

    private static string Snip(string body, int max = 80)
    {
        var oneLine = body.ReplaceLineEndings(" ");
        return oneLine.Length <= max ? oneLine : string.Concat(oneLine.AsSpan(0, max - 1).TrimEnd(), "…");
    }

    private static FactView ToView(PlaceFact f) => new(f.Key, f.Value, f.Source, f.SourceUrl, f.AsOf);
}
