using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using HouseChat.Web.Admin;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

/// <summary>
/// The personal record of a home page: publishing, the flat's facts, private notes and private photos.
/// Claimants only; everyone else is told "not found" so the page's existence isn't revealed.
/// </summary>
public sealed class HomeService(HouseChatDb db, ICurrentUser me, MediaStore media) : IHomeService
{
    public const int MaxNoteLength = 2000;
    public const int MaxPhotos = 30;

    private const string CarpetAreaKey = "Carpet area";
    private const string FacingKey = "Facing";
    private const string ConfigKey = "Config";
    private const string FloorKey = "Floor";

    /// <summary>The home page when the signed-in member is a claimant of it; otherwise a failure to return.</summary>
    private async Task<(long Uid, Place? Place, WriteResult? Fail)> ClaimantPageAsync(long placeId, CancellationToken ct)
    {
        if (await me.GetUserIdAsync() is not { } uid) return (0, null, Gate.SignIn);
        Gate.Fresh(db);
        if (!await Gate.IsClaimantAsync(db, uid, placeId, ct)) return (uid, null, Gate.Missing);
        var place = await db.Places.Include(p => p.Parent).FirstOrDefaultAsync(p => p.Id == placeId && p.MergedIntoId == null, ct);
        return place is null ? (uid, null, Gate.Missing) : (uid, place, null);
    }

    public async Task<HomeRecord?> GetAsync(long placeId, CancellationToken ct = default)
    {
        var (uid, place, fail) = await ClaimantPageAsync(placeId, ct);
        if (fail is not null || place is null) return null;

        var facts = await db.PlaceFacts.AsNoTracking().Where(f => f.PlaceId == placeId && f.Group == FactGroups.Home).ToListAsync(ct);
        string? Fact(string key) => facts.Where(f => f.Key == key).OrderByDescending(f => f.Id).Select(f => f.Value).FirstOrDefault();
        var publishedBy = place.PublishedById is { } pb
            ? await db.Users.Where(u => u.Id == pb).Select(u => u.DisplayName).SingleOrDefaultAsync(ct)
            : null;
        var coClaimants = await db.UnitClaims.Where(c => c.UserId != uid && c.Status == ClaimStatus.Accepted && db.ProjectUnits.Any(u => u.Id == c.UnitId && u.HomePlaceId == placeId)).CountAsync(ct);

        var notes = await db.HomeNotes.AsNoTracking().Where(n => n.PlaceId == placeId)
            .OrderBy(n => n.CreatedAt).ThenBy(n => n.Id)
            .Select(n => new { n.Id, n.Body, n.UserId, n.CreatedAt, n.EditedAt, Author = db.Users.Where(u => u.Id == n.UserId).Select(u => u.DisplayName).FirstOrDefault() })
            .ToListAsync(ct);
        var photos = await db.HomePhotos.AsNoTracking().Where(p => p.PlaceId == placeId)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(ct);

        return new HomeRecord(
            place.Id, place.PublicSlug, place.DisplayName, place.IsPublished, place.IsPublished ? publishedBy : null, place.PublishedAt,
            coClaimants,
            new HomeFacts(place.Config, Fact(CarpetAreaKey), Fact(FacingKey), place.Floor),
            notes.Select(n => new HomeNoteView(n.Id, n.Body, n.Author ?? "Former member", n.UserId == uid, n.CreatedAt, n.EditedAt is not null)).ToList(),
            photos.Select(p => new HomePhotoView(p.Id, p.Url, p.Caption, p.CreatedAt, p.AddedById == uid)).ToList());
    }

    public async Task<WriteResult> PublishAsync(long placeId, CancellationToken ct = default)
    {
        var (uid, place, fail) = await ClaimantPageAsync(placeId, ct);
        if (fail is not null || place is null) return fail!;
        if (place.IsPublished) return WriteResults.Ok;
        place.IsPublished = true;
        place.PublishedById = uid;
        place.PublishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return WriteResults.Ok;
    }

    public async Task<WriteResult> UnpublishAsync(long placeId, CancellationToken ct = default)
    {
        var (_, place, fail) = await ClaimantPageAsync(placeId, ct);
        if (fail is not null || place is null) return fail!;
        place.IsPublished = false;
        place.PublishedById = null;
        place.PublishedAt = null;
        await db.SaveChangesAsync(ct);
        return WriteResults.Ok;
    }

    public async Task<WriteResult> SetFactsAsync(long placeId, HomeFacts facts, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var (_, place, fail) = await ClaimantPageAsync(placeId, ct);
        if (fail is not null || place is null) return fail!;

        var config = Clean(facts.Config);
        var area = Clean(facts.CarpetArea);
        var facing = Clean(facts.Facing);
        if (config?.Length > 40 || area?.Length > 40 || facing?.Length > 20) return new(WriteStatus.Invalid, "One of those entries is too long.");
        if (facts.Floor is < 0 or > 200) return new(WriteStatus.Invalid, "Floor must be between 0 and 200.");

        var unit = await db.ProjectUnits.FirstOrDefaultAsync(u => u.HomePlaceId == placeId, ct);
        var existing = await db.PlaceFacts.Where(f => f.PlaceId == placeId && f.Group == FactGroups.Home).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        Set(ConfigKey, config);
        Set(CarpetAreaKey, area);
        Set(FacingKey, facing);
        Set(FloorKey, facts.Floor?.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // The header and cards read the page's own columns: clearing a fact falls back to what the unit list says.
        place.Config = config ?? unit?.Config;
        place.Floor = facts.Floor ?? unit?.Floor;
        if (place.Parent is { } project) place.Name = $"{Place.UnitLabel(place.Tower, place.Floor, place.Config)}, {project.Name}";
        await db.SaveChangesAsync(ct);
        return WriteResults.Ok;

        void Set(string key, string? value)
        {
            db.PlaceFacts.RemoveRange(existing.Where(f => f.Key == key));
            if (value is not null)
                db.PlaceFacts.Add(new PlaceFact { PlaceId = placeId, Group = FactGroups.Home, Key = key, Value = value, Source = PlaceSource.User, AsOf = now });
        }
    }

    public async Task<WriteResult<HomeNoteView>> AddNoteAsync(long placeId, string body, CancellationToken ct = default)
    {
        var (uid, place, fail) = await ClaimantPageAsync(placeId, ct);
        if (fail is not null || place is null) return WriteResults.Fail<HomeNoteView>(fail!);
        var text = Clean(body);
        if (text is null || text.Length > MaxNoteLength) return WriteResults.Fail<HomeNoteView>(WriteStatus.Invalid, $"Notes can be 1 to {MaxNoteLength} characters.");
        var note = new HomeNote { PlaceId = placeId, UserId = uid, Body = text };
        db.HomeNotes.Add(note);
        await db.SaveChangesAsync(ct);
        var author = await db.Users.Where(u => u.Id == uid).Select(u => u.DisplayName).SingleAsync(ct);
        return WriteResults.Success(new HomeNoteView(note.Id, note.Body, author, true, note.CreatedAt, false));
    }

    public async Task<WriteResult> EditNoteAsync(long noteId, string body, CancellationToken ct = default)
    {
        var (note, fail) = await OwnNoteAsync(noteId, ct);
        if (fail is not null || note is null) return fail!;
        var text = Clean(body);
        if (text is null || text.Length > MaxNoteLength) return new(WriteStatus.Invalid, $"Notes can be 1 to {MaxNoteLength} characters.");
        note.Body = text;
        note.EditedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return WriteResults.Ok;
    }

    public async Task<WriteResult> DeleteNoteAsync(long noteId, CancellationToken ct = default)
    {
        var (note, fail) = await OwnNoteAsync(noteId, ct);
        if (fail is not null || note is null) return fail!;
        db.HomeNotes.Remove(note);
        await db.SaveChangesAsync(ct);
        return WriteResults.Ok;
    }

    /// <summary>The note, when the member is still a claimant of its page and wrote it. A co-owner's note is "not found" to edit.</summary>
    private async Task<(HomeNote? Note, WriteResult? Fail)> OwnNoteAsync(long noteId, CancellationToken ct)
    {
        if (await me.GetUserIdAsync() is not { } uid) return (null, Gate.SignIn);
        Gate.Fresh(db);
        var note =await db.HomeNotes.FirstOrDefaultAsync(n => n.Id == noteId, ct);
        if (note is null || !await Gate.IsClaimantAsync(db, uid, note.PlaceId, ct)) return (null, Gate.Missing);
        return note.UserId == uid ? (note, null) : (null, new WriteResult(WriteStatus.Forbidden, "You can only change your own notes."));
    }

    public async Task<WriteResult<HomePhotoView>> AddPhotoAsync(long placeId, PhotoUpload photo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var (uid, place, fail) = await ClaimantPageAsync(placeId, ct);
        if (fail is not null || place is null) return WriteResults.Fail<HomePhotoView>(fail!);
        if (photo.Caption.Length > 120) return WriteResults.Fail<HomePhotoView>(WriteStatus.Invalid, "Captions can be up to 120 characters.");
        if (await db.HomePhotos.CountAsync(p => p.PlaceId == placeId, ct) >= MaxPhotos)
            return WriteResults.Fail<HomePhotoView>(WriteStatus.Invalid, $"A home can keep up to {MaxPhotos} private photos.");

        string url;
        try
        {
            url = await media.SavePrivateAsync(photo.Content, ct);
        }
        catch (InvalidDataException ex)
        {
            return WriteResults.Fail<HomePhotoView>(WriteStatus.Invalid, ex.Message);
        }
        var row = new HomePhoto { PlaceId = placeId, Url = url, Caption = photo.Caption.Trim(), AddedById = uid };
        db.HomePhotos.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            media.Delete(url);
            throw;
        }
        return WriteResults.Success(new HomePhotoView(row.Id, row.Url, row.Caption, row.CreatedAt, true));
    }

    public async Task<WriteResult> DeletePhotoAsync(long photoId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        Gate.Fresh(db);
        var photo = await db.HomePhotos.FirstOrDefaultAsync(p => p.Id == photoId, ct);
        if (photo is null || !await Gate.IsClaimantAsync(db, uid, photo.PlaceId, ct)) return Gate.Missing;
        // As with notes, a co-owner's photo is theirs to remove.
        if (photo.AddedById != uid) return new(WriteStatus.Forbidden, "You can only remove photos you added.");
        db.HomePhotos.Remove(photo);
        await db.SaveChangesAsync(ct);
        media.Delete(photo.Url);
        return WriteResults.Ok;
    }

    public async Task<IReadOnlyList<ClaimRequest>> GetClaimRequestsAsync(long? placeId = null, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return [];
        // Accepted claimants only: for anyone else the answer is simply "no requests".
        var mine = db.UnitClaims.Where(c => c.UserId == uid && c.Status == ClaimStatus.Accepted).Select(c => c.UnitId);
        var rows = await db.UnitClaims.AsNoTracking()
            .Where(c => c.Status == ClaimStatus.Pending && mine.Contains(c.UnitId))
            .Join(db.ProjectUnits.Where(u => u.HomePlaceId != null && (placeId == null || u.HomePlaceId == placeId)), c => c.UnitId, u => u.Id, (c, u) => new { c.UserId, c.CreatedAt, u.ProjectId, HomeId = u.HomePlaceId!.Value })
            .Join(db.Places, x => x.HomeId, p => p.Id, (x, p) => new { x.UserId, x.CreatedAt, x.ProjectId, x.HomeId, p.PublicSlug, p.Name, p.Tower, p.Floor, p.Config })
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.UserId)
            .Select(x => new
            {
                x.UserId, x.CreatedAt, x.HomeId, x.PublicSlug, x.Tower, x.Floor, x.Config,
                Name = db.Users.Where(u => u.Id == x.UserId).Select(u => u.DisplayName).FirstOrDefault(),
                Role = db.Memberships.Where(m => m.UserId == x.UserId && m.PlaceId == x.ProjectId).Select(m => (MembershipRole?)m.Role).FirstOrDefault(),
            })
            .ToListAsync(ct);
        return rows.Select(r => new ClaimRequest(r.HomeId, Place.UnitLabel(r.Tower, r.Floor, r.Config), r.PublicSlug, r.UserId, r.Name ?? "Former member", r.Role ?? MembershipRole.Buyer, r.CreatedAt)).ToList();
    }

    public Task<WriteResult> AcceptClaimAsync(long placeId, long userId, CancellationToken ct = default) =>
        DecideAsync(placeId, userId, ClaimDecisions.AcceptAsync, ct);

    public Task<WriteResult> DeclineClaimAsync(long placeId, long userId, CancellationToken ct = default) =>
        DecideAsync(placeId, userId, ClaimDecisions.DeclineAsync, ct);

    private async Task<WriteResult> DecideAsync(long placeId, long userId, Func<HouseChatDb, long, long, long?, CancellationToken, Task<bool>> decide, CancellationToken ct)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        Gate.Fresh(db);
        if (!await Gate.IsClaimantAsync(db, uid, placeId, ct)) return Gate.Missing; // only accepted claimants decide
        var unitId = await db.ProjectUnits.Where(u => u.HomePlaceId == placeId).Select(u => (long?)u.Id).FirstOrDefaultAsync(ct);
        if (unitId is null || !await decide(db, unitId.Value, userId, uid, ct)) return new(WriteStatus.NotFound, "That request is no longer waiting.");
        return WriteResults.Ok;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
