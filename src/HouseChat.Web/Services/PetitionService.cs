using System.Text;
using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

/// <summary>
/// Petitions (section 3.5). Writes start from what the database says now (<see cref="Gate.Fresh"/>) and publish a live-update
/// event after saving. Flat numbers never leave through a read model: only <see cref="ExportCsvAsync"/> writes one, for the
/// organiser, and only for signers who ticked "include my flat number". A petition past its closing date is closed on the
/// next read or write (see <see cref="ExpireAsync"/>).
/// </summary>
public sealed class PetitionService(HouseChatDb db, ICurrentUser me, IPlaceEvents events, IPostingPolicy policy) : IPetitionService
{
    public const int MaxTitle = 120;
    public const int MaxBody = 4000;
    public const int MaxAddressedTo = 120;
    public const int MinName = 2;
    public const int MaxName = 80;
    public const int MaxUpdate = 500;
    public const int MaxOutcome = 200;
    /// <summary>How many closed petitions the Board lists.</summary>
    public const int RecentlyClosed = 10;

    private static WriteResult Invalid(string why) => new(WriteStatus.Invalid, why);

    private static readonly WriteResult Missing = new(WriteStatus.NotFound, "That petition doesn't exist.");

    /// <summary>Exact floor for now (design question Q5 may turn it into a band for small buildings); every read model and the export use this one place.</summary>
    internal static string? FloorBand(int? floor) => floor is null ? null : floor == 0 ? "ground floor" : $"floor {floor}";

    // ---------- reads ----------

    public async Task<PetitionStartOptions> GetStartOptionsAsync(long projectId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return new PetitionStartOptions(false, []);
        var place = await db.Places.VisibleTo(db, uid).AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId && p.Kind == PlaceKind.Project && p.MergedIntoId == null, ct);
        var role = place is null ? null : await db.Memberships.Where(m => m.UserId == uid && m.PlaceId == projectId).Select(m => (MembershipRole?)m.Role).SingleOrDefaultAsync(ct);
        if (place is null || role is null || !place.IsPublished) return new PetitionStartOptions(false, []);
        var may = (await policy.PetitionStartersAsync(projectId, ct)).Contains(role.Value);
        return new PetitionStartOptions(may, may ? await policy.MaxSignRolesAsync(projectId, ct) : []);
    }

    public async Task<PetitionBoard> GetBoardAsync(long projectId, CancellationToken ct = default)
    {
        var uid = await me.GetUserIdAsync();
        if (!await db.Places.VisibleTo(db, uid).AnyAsync(p => p.Id == projectId && p.Kind == PlaceKind.Project && p.MergedIntoId == null, ct))
            return new PetitionBoard([], []);
        await ExpireAsync(ct);

        IQueryable<Petition> forProject = db.Petitions.AsNoTracking().Where(p => p.PlaceId == projectId);
        var open = await Summaries(forProject.Where(p => p.Status == PetitionStatus.Open)
            .OrderBy(p => p.ClosesAt == null).ThenBy(p => p.ClosesAt).ThenByDescending(p => p.CreatedAt), uid).ToListAsync(ct);
        var closed = await Summaries(forProject.Where(p => p.Status == PetitionStatus.Closed)
            .OrderByDescending(p => p.ClosedAt).ThenByDescending(p => p.Id).Take(RecentlyClosed), uid).ToListAsync(ct);
        return new PetitionBoard(open.Select(Summary).ToList(), closed.Select(Summary).ToList());
    }

    private IQueryable<SummaryRow> Summaries(IQueryable<Petition> petitions, long? uid) => petitions.Select(p => new SummaryRow(
        p.Id, p.Title, p.AddressedTo, p.Status, p.Outcome, p.ClosesAt, p.ClosedAt, p.AllowedRoles,
        db.PetitionSignatures.Count(s => s.PetitionId == p.Id && s.WithdrawnAt == null),
        uid != null && db.PetitionSignatures.Any(s => s.PetitionId == p.Id && s.UserId == uid && s.WithdrawnAt == null)));

    private sealed record SummaryRow(long Id, string Title, string AddressedTo, PetitionStatus Status, string? Outcome, DateTimeOffset? ClosesAt,
        DateTimeOffset? ClosedAt, List<MembershipRole> AllowedRoles, int Signed, bool SignedByMe);

    private static PetitionSummary Summary(SummaryRow r) =>
        new(r.Id, r.Title, r.AddressedTo, r.Status, r.Outcome, r.ClosesAt, r.ClosedAt, r.Signed, r.AllowedRoles, r.SignedByMe);

    public async Task<PetitionDetail?> GetAsync(long petitionId, CancellationToken ct = default)
    {
        var uid = await me.GetUserIdAsync();
        await ExpireAsync(ct);
        return await DetailAsync(petitionId, uid, ct);
    }

    private async Task<PetitionDetail?> DetailAsync(long petitionId, long? uid, CancellationToken ct)
    {
        var p = await db.Petitions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == petitionId && x.Status != PetitionStatus.Removed, ct);
        if (p is null) return null;
        var place = await db.Places.VisibleTo(db, uid).AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.PlaceId && x.MergedIntoId == null, ct);
        if (place is null) return null;

        var role = uid is { } u ? await db.Memberships.Where(m => m.UserId == u && m.PlaceId == p.PlaceId).Select(m => (MembershipRole?)m.Role).SingleOrDefaultAsync(ct) : null;
        var isMember = role is not null;
        var isModerator = uid is { } mu && await IsModeratorAsync(mu, ct);
        var organiser = await db.Users.AsNoTracking().Where(x => x.Id == p.OrganiserId).Select(x => x.DisplayName).SingleOrDefaultAsync(ct) ?? "Former member";

        // Never selects the flat number: only the tower and floor of the signer's flat.
        var rows = await (from s in db.PetitionSignatures.AsNoTracking()
                          where s.PetitionId == p.Id && s.WithdrawnAt == null
                          join un in db.ProjectUnits.AsNoTracking() on s.UnitId equals un.Id into units
                          from unit in units.DefaultIfEmpty()
                          orderby s.CreatedAt descending, s.UserId
                          select new { s.UserId, s.SignedName, s.Role, s.CreatedAt, s.UnitId, Tower = unit.Tower, Floor = unit.Floor, s.IncludeFlatNo })
            .ToListAsync(ct);

        var counts = new PetitionCounts(
            rows.Count,
            rows.GroupBy(r => r.Role).Select(g => new RoleCount(g.Key, g.Count())).OrderByDescending(r => r.Count).ThenBy(r => r.Role).ToList(),
            rows.Where(r => r.UnitId != null).Select(r => r.UnitId).Distinct().Count());
        var signers = isMember
            ? rows.Select(r => new SignerView(r.SignedName, r.Role, r.UnitId is null ? null : r.Tower, r.UnitId is null ? null : FloorBand(r.Floor), r.CreatedAt)).ToList()
            : null;
        var mine = rows.FirstOrDefault(r => r.UserId == uid);
        var updates = await db.PetitionUpdates.AsNoTracking().Where(x => x.PetitionId == p.Id)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Select(x => new PetitionUpdateView(x.Id, x.Body, x.CreatedAt)).ToListAsync(ct);
        var thread = await db.Threads.AsNoTracking().Where(t => t.Id == p.ThreadId).Select(t => new { t.Key, t.Title }).SingleAsync(ct);
        var replies = await db.Posts.CountAsync(x => x.ParentId == p.PostId && x.DeletedAt == null, ct);

        string? whyNot = null;
        if (isMember)
        {
            if (p.Status != PetitionStatus.Open) whyNot = "This petition is closed.";
            else if (mine is not null) whyNot = "You've signed this petition.";
            else if (PostingDefaults.NeverSign.Contains(role!.Value) || !p.AllowedRoles.Contains(role.Value)) whyNot = $"Open to: {OpenTo(p.AllowedRoles)}.";
        }
        var isOrganiser = uid is not null && p.OrganiserId == uid;
        // Whether the signing sheet may offer "include my flat number": the same accepted-claim rule SignAsync uses.
        var hasFlat = isMember && await db.UnitClaims.AnyAsync(c => c.UserId == uid && c.Status == ClaimStatus.Accepted
            && db.ProjectUnits.Any(x => x.Id == c.UnitId && x.ProjectId == p.PlaceId), ct);
        return new PetitionDetail(
            p.Id, p.PlaceId, place.PublicSlug, p.Title, p.Body, p.AddressedTo, organiser, p.Status, p.Outcome, p.CreatedAt, p.ClosesAt, p.ClosedAt,
            p.AllowedRoles, counts, signers, updates, new PetitionDiscussion(p.PostId, thread.Key, thread.Title, replies),
            isMember, isOrganiser, isMember && whyNot is null, whyNot,
            mine is null ? null : new MySignature(mine.SignedName, mine.IncludeFlatNo, mine.CreatedAt),
            isOrganiser || isModerator, hasFlat);
    }

    /// <summary>"owners of flats, tenants / residents and prospective buyers", the way the card says who may sign.</summary>
    private static string OpenTo(IReadOnlyList<MembershipRole> roles) => Fmt.OpenTo(roles);

    // ---------- writes ----------

    public async Task<WriteResult<PetitionDetail>> CreateAsync(NewPetition petition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(petition);
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<PetitionDetail>(Gate.SignIn);
        Gate.Fresh(db);
        var place = await Gate.PlaceAsync(db, uid, petition.PlaceId, ct);
        if (place is null || place.Kind != PlaceKind.Project) return WriteResults.Fail<PetitionDetail>(Gate.Missing);
        if (await Gate.TakePartAsync(db, uid, place, ct) is { } blocked) return WriteResults.Fail<PetitionDetail>(blocked);
        var role = (await Gate.MembershipAsync(db, uid, place.Id, ct))!.Role;
        if (!(await policy.PetitionStartersAsync(place.Id, ct)).Contains(role))
            return WriteResults.Fail<PetitionDetail>(WriteStatus.Forbidden, "Your role can't start petitions here.");

        var title = (petition.Title ?? "").Trim();
        var body = (petition.Body ?? "").Trim();
        var to = (petition.AddressedTo ?? "").Trim();
        if (title.Length is 0 or > MaxTitle) return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, $"Give the petition a title of 1 to {MaxTitle} characters.");
        if (body.Length is 0 or > MaxBody) return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, $"Describe the demand in 1 to {MaxBody} characters.");
        if (to.Length is 0 or > MaxAddressedTo) return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, $"Say who it is addressed to, up to {MaxAddressedTo} characters.");
        if (petition.ClosesAt is { } closes && closes <= DateTimeOffset.UtcNow) return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, "The closing date must be in the future.");

        var roles = (petition.AllowedRoles ?? []).Distinct().OrderBy(r => PostingDefaults.Roles.ToList().IndexOf(r)).ToList();
        var allowed = await policy.MaxSignRolesAsync(place.Id, ct);
        if (roles.Count == 0) return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, "Choose who may sign.");
        if (roles.Any(r => !allowed.Contains(r))) return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, "Some of those roles can't sign petitions here.");

        var thread = await db.Threads.FirstOrDefaultAsync(t => t.PlaceId == place.Id && t.Key == petition.ThreadKey, ct);
        if (thread is null || thread.Key == TopicKeys.Reviews) return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, "Pick a topic for the petition's discussion.");
        if (thread.Key == TopicKeys.Residents && !place.ResidentsOpen) return WriteResults.Fail<PetitionDetail>(WriteStatus.Forbidden, "Residents opens once the project is ready to move.");
        // The card is a post in that topic, so the organiser must be allowed to post there too.
        if (await policy.PermissionAsync(place.Id, thread.Key, role, ct) != TopicAccess.Post)
            return WriteResults.Fail<PetitionDetail>(WriteStatus.Forbidden, "You can't post in that topic, so start the petition from one you can.");

        var card = new Post { ThreadId = thread.Id, PlaceId = place.Id, UserId = uid, Kind = PostKind.Petition, Body = title };
        var entity = new Petition
        {
            PlaceId = place.Id, ThreadId = thread.Id, OrganiserId = uid, Title = title, Body = body, AddressedTo = to,
            ClosesAt = petition.ClosesAt?.ToUniversalTime(), AllowedRoles = roles, Status = PetitionStatus.Open,
        };
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            db.Posts.Add(card);
            await db.SaveChangesAsync(ct);
            entity.PostId = card.Id;
            db.Petitions.Add(entity);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        events.Publish(new PlaceEvent(PlaceEventKind.PostAdded, place.Id, card.Id));
        events.Publish(new PlaceEvent(PlaceEventKind.PetitionCreated, place.Id, card.Id));
        return await ReturnAsync(entity.Id, uid, ct);
    }

    public async Task<WriteResult<PetitionDetail>> SignAsync(long petitionId, SignPetition sign, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sign);
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<PetitionDetail>(Gate.SignIn);
        Gate.Fresh(db);
        await ExpireAsync(ct);
        var (p, place, fail) = await OpenPetitionAsync(uid, petitionId, ct);
        if (p is null || place is null) return WriteResults.Fail<PetitionDetail>(fail!);
        if (await Gate.TakePartAsync(db, uid, place, ct) is { } blocked) return WriteResults.Fail<PetitionDetail>(blocked);
        if (p.Status != PetitionStatus.Open) return WriteResults.Fail<PetitionDetail>(WriteStatus.Conflict, "This petition is closed.");

        var role = (await Gate.MembershipAsync(db, uid, place.Id, ct))!.Role;
        if (PostingDefaults.NeverSign.Contains(role) || !p.AllowedRoles.Contains(role))
            return WriteResults.Fail<PetitionDetail>(WriteStatus.Forbidden, $"This petition is open to {OpenTo(p.AllowedRoles)}.");

        var name = (sign.Name ?? "").Trim();
        if (name.Length < MinName || name.Length > MaxName || name.Any(char.IsControl))
            return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, $"Sign with your full name ({MinName} to {MaxName} characters).");
        if (!sign.ConfirmRealName) return WriteResults.Fail<PetitionDetail>(WriteStatus.Invalid, "Tick the box to confirm this is your real name.");

        // The flat comes from an accepted claim in this project (a pending or declined claim counts for nothing).
        var unitId = await db.UnitClaims.Where(c => c.UserId == uid && c.Status == ClaimStatus.Accepted && db.ProjectUnits.Any(x => x.Id == c.UnitId && x.ProjectId == place.Id))
            .OrderBy(c => c.UnitId).Select(c => (long?)c.UnitId).FirstOrDefaultAsync(ct);

        // Hold the petition row until the signature is saved: a close (organiser, moderator or the closing date) that lands
        // meanwhile waits for it, and one that landed first is seen here, so nobody signs a closed petition.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockOpenAsync(p.Id, ct)) return WriteResults.Fail<PetitionDetail>(WriteStatus.Conflict, "This petition is closed.");
        var existing = await db.PetitionSignatures.FirstOrDefaultAsync(s => s.PetitionId == p.Id && s.UserId == uid, ct);
        if (existing is { WithdrawnAt: null }) return WriteResults.Fail<PetitionDetail>(WriteStatus.Conflict, "You've already signed this petition.");
        if (existing is null)
        {
            db.PetitionSignatures.Add(new PetitionSignature { PetitionId = p.Id, UserId = uid, SignedName = name, Role = role, UnitId = unitId, IncludeFlatNo = sign.IncludeFlatNo && unitId is not null });
        }
        else
        {
            // Signing again after withdrawing starts a fresh signature on the same row.
            existing.SignedName = name;
            existing.Role = role;
            existing.UnitId = unitId;
            existing.IncludeFlatNo = sign.IncludeFlatNo && unitId is not null;
            existing.CreatedAt = DateTimeOffset.UtcNow;
            existing.WithdrawnAt = null;
        }
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Signed twice at once: the other one won the key.
            db.ChangeTracker.Clear();
            return WriteResults.Fail<PetitionDetail>(WriteStatus.Conflict, "You've already signed this petition.");
        }
        events.Publish(new PlaceEvent(PlaceEventKind.PetitionSigned, place.Id, p.PostId));
        return await ReturnAsync(p.Id, uid, ct);
    }

    public async Task<WriteResult<PetitionDetail>> WithdrawAsync(long petitionId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<PetitionDetail>(Gate.SignIn);
        Gate.Fresh(db);
        await ExpireAsync(ct);
        var (p, place, fail) = await OpenPetitionAsync(uid, petitionId, ct);
        if (p is null || place is null) return WriteResults.Fail<PetitionDetail>(fail!);
        const string closedNoWithdraw = "This petition is closed, so signatures can't be withdrawn.";
        if (p.Status != PetitionStatus.Open) return WriteResults.Fail<PetitionDetail>(WriteStatus.Conflict, closedNoWithdraw);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockOpenAsync(p.Id, ct)) return WriteResults.Fail<PetitionDetail>(WriteStatus.Conflict, closedNoWithdraw);
        var signature = await db.PetitionSignatures.FirstOrDefaultAsync(s => s.PetitionId == p.Id && s.UserId == uid && s.WithdrawnAt == null, ct);
        if (signature is null) return WriteResults.Fail<PetitionDetail>(WriteStatus.NotFound, "You haven't signed this petition.");
        signature.WithdrawnAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        events.Publish(new PlaceEvent(PlaceEventKind.PetitionSigned, place.Id, p.PostId));
        return await ReturnAsync(p.Id, uid, ct);
    }

    public async Task<WriteResult<PetitionUpdateView>> PostUpdateAsync(long petitionId, string body, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<PetitionUpdateView>(Gate.SignIn);
        Gate.Fresh(db);
        await ExpireAsync(ct);
        var (p, place, fail) = await OpenPetitionAsync(uid, petitionId, ct);
        if (p is null || place is null) return WriteResults.Fail<PetitionUpdateView>(fail!);
        if (p.OrganiserId != uid) return WriteResults.Fail<PetitionUpdateView>(WriteStatus.Forbidden, "Only the organiser posts updates.");
        var text = (body ?? "").Trim();
        if (text.Length is 0 or > MaxUpdate) return WriteResults.Fail<PetitionUpdateView>(WriteStatus.Invalid, $"Write a short update of 1 to {MaxUpdate} characters.");
        var update = new PetitionUpdate { PetitionId = p.Id, Body = text };
        db.PetitionUpdates.Add(update);
        await db.SaveChangesAsync(ct);
        events.Publish(new PlaceEvent(PlaceEventKind.PetitionUpdated, place.Id, p.PostId));
        return WriteResults.Success(new PetitionUpdateView(update.Id, update.Body, update.CreatedAt));
    }

    public async Task<WriteResult> CloseAsync(long petitionId, string? outcome, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        Gate.Fresh(db);
        await ExpireAsync(ct);
        var (p, place, fail) = await OpenPetitionAsync(uid, petitionId, ct);
        if (p is null || place is null) return fail!;
        var moderator = await IsModeratorAsync(uid, ct);
        if (p.OrganiserId != uid && !moderator) return new WriteResult(WriteStatus.Forbidden, "Only the organiser can close a petition.");
        if (p.Status != PetitionStatus.Open) return new WriteResult(WriteStatus.Conflict, "This petition is already closed.");
        var text = (outcome ?? "").Trim();
        if (text.Length > MaxOutcome) return Invalid($"Describe the outcome in up to {MaxOutcome} characters.");
        if (text.Length == 0 && p.OrganiserId == uid) return Invalid("Say how it ended, for example \"Sent to the builder on 2 Dec\".");
        p.Status = PetitionStatus.Closed;
        p.ClosedAt = DateTimeOffset.UtcNow;
        p.Outcome = text.Length == 0 ? "Closed by a moderator" : text;
        await db.SaveChangesAsync(ct);
        events.Publish(new PlaceEvent(PlaceEventKind.PetitionClosed, place.Id, p.PostId));
        return WriteResults.Ok;
    }

    public async Task<WriteResult> RemoveAsync(long petitionId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        Gate.Fresh(db);
        var (p, place, fail) = await OpenPetitionAsync(uid, petitionId, ct);
        if (p is null || place is null) return fail!;
        if (!await IsModeratorAsync(uid, ct)) return new WriteResult(WriteStatus.Forbidden, "Only moderators remove petitions.");
        p.Status = PetitionStatus.Removed;
        p.ClosedAt ??= DateTimeOffset.UtcNow;
        var card = await db.Posts.FirstOrDefaultAsync(x => x.Id == p.PostId, ct);
        if (card is not null) card.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        events.Publish(new PlaceEvent(PlaceEventKind.PostDeleted, place.Id, p.PostId));
        events.Publish(new PlaceEvent(PlaceEventKind.PetitionClosed, place.Id, p.PostId));
        return WriteResults.Ok;
    }

    public async Task<PetitionExport?> ExportCsvAsync(long petitionId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return null;
        var p = await db.Petitions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == petitionId && x.OrganiserId == uid && x.Status != PetitionStatus.Removed, ct);
        if (p is null) return null;
        // Names go to members only: an organiser who has since left the project (or can no longer see it) gets nothing.
        if (await db.Places.VisibleTo(db, uid).AnyAsync(x => x.Id == p.PlaceId && x.MergedIntoId == null, ct) is false
            || await Gate.MembershipAsync(db, uid, p.PlaceId, ct) is null) return null;

        // The only query in the app that selects a flat number into a read path: only the ones signers allowed.
        var rows = await (from s in db.PetitionSignatures.AsNoTracking()
                          where s.PetitionId == p.Id && s.WithdrawnAt == null
                          join un in db.ProjectUnits.AsNoTracking() on s.UnitId equals un.Id into units
                          from unit in units.DefaultIfEmpty()
                          orderby s.CreatedAt, s.UserId
                          select new { s.SignedName, s.Role, Tower = unit.Tower, Floor = unit.Floor, HasUnit = s.UnitId != null, Flat = s.IncludeFlatNo ? unit.UnitNoPrivate : null })
            .ToListAsync(ct);

        var sb = new StringBuilder("Name,Role,Tower,Floor band,Flat number\r\n");
        foreach (var r in rows)
            sb.Append(string.Join(',', Cell(r.SignedName), Cell(Fmt.Role(r.Role)), Cell(r.HasUnit ? r.Tower : null), Cell(r.HasUnit ? FloorBand(r.Floor) : null), Cell(r.Flat))).Append("\r\n");
        return new PetitionExport($"petition-{p.Id}-signatures.csv", sb.ToString());
    }

    /// <summary>One CSV field. Quoted when needed, and a leading = + - @ is defused so a spreadsheet never runs a typed name as a formula.</summary>
    public static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    // ---------- helpers ----------

    /// <summary>The petition (tracked, not removed) and its project, when the member may see the project.</summary>
    private async Task<(Petition? Petition, Place? Place, WriteResult? Fail)> OpenPetitionAsync(long uid, long petitionId, CancellationToken ct)
    {
        var p = await db.Petitions.FirstOrDefaultAsync(x => x.Id == petitionId && x.Status != PetitionStatus.Removed, ct);
        var place = p is null ? null : await Gate.PlaceAsync(db, uid, p.PlaceId, ct);
        return p is null || place is null ? (null, null, Missing) : (p, place, null);
    }

    private async Task<WriteResult<PetitionDetail>> ReturnAsync(long petitionId, long? uid, CancellationToken ct)
    {
        var detail = await DetailAsync(petitionId, uid, ct);
        return detail is null ? WriteResults.Fail<PetitionDetail>(Missing) : WriteResults.Success(detail);
    }

    /// <summary>
    /// Inside a transaction: locks the petition row (FOR UPDATE) and says whether it is still open and not past its closing date.
    /// Closing writes the same row, so it waits for this transaction, and a close that committed first is what this reads.
    /// </summary>
    private async Task<bool> LockOpenAsync(long petitionId, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<PetitionLock>($"SELECT status, closes_at FROM petitions WHERE id = {petitionId} FOR UPDATE")
            .ToListAsync(ct);
        return rows is [var row] && row.Status == nameof(PetitionStatus.Open) && (row.ClosesAt is null || row.ClosesAt > DateTimeOffset.UtcNow);
    }

    private sealed record PetitionLock(string Status, DateTimeOffset? ClosesAt);

    private Task<bool> IsModeratorAsync(long uid, CancellationToken ct) => db.Users.AnyAsync(u => u.Id == uid && u.IsModerator, ct);

    /// <summary>Closes the open petitions whose closing date has passed (outcome left empty: it simply ran out). Run before reads and signs.</summary>
    private async Task ExpireAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await db.Petitions.Where(p => p.Status == PetitionStatus.Open && p.ClosesAt != null && p.ClosesAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PetitionStatus.Closed).SetProperty(p => p.ClosedAt, p => p.ClosesAt), ct);
    }
}
