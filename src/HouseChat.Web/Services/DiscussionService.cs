using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using HouseChat.Web.Admin;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

/// <summary>
/// Posting, replying, reviewing, reacting and polls. A member of a published page may take part; on a project, what their role may
/// do in each topic is the posting policy (section 3.5): Post = messages, replies, polls, deals; Ask = questions only, and replies
/// under their own questions; Read = nothing. Reactions and votes are not policy-bound, and nor is editing or deleting your own message.
/// Everything is checked here against the signed-in member, and each success publishes a live-update event once it is saved.
/// </summary>
public sealed class DiscussionService(HouseChatDb db, ICurrentUser me, IPlaceEvents events, MediaStore media, IPlaceService places, IPostingPolicy policy) : IDiscussionService
{
    public const int MaxBodyLength = 2000;
    public const int MaxPhotosPerPost = 4;
    public const int MaxQuestionLength = 300;
    public const int MaxPollOptions = 10;
    public const int MaxOptionLength = 120;

    private static readonly PostKind[] PropertyKinds = [PostKind.Comment, PostKind.Question, PostKind.Update];

    private static WriteResult Invalid(string why) => new(WriteStatus.Invalid, why);

    public async Task<WriteResult<ChatMessage>> PostAsync(NewPost post, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(post);
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<ChatMessage>(Gate.SignIn);
        Gate.Fresh(db);
        var place = await Gate.PlaceAsync(db, uid, post.PlaceId, ct);
        if (place is null) return WriteResults.Fail<ChatMessage>(Gate.Missing);
        if (await Gate.TakePartAsync(db, uid, place, ct) is { } blocked) return WriteResults.Fail<ChatMessage>(blocked);
        // A poll needs its options: it is only made by CreatePollAsync, never as a bare message of kind Poll.
        if (post.Kind == PostKind.Poll) return WriteResults.Fail<ChatMessage>(Invalid("Start a poll with the poll form."));

        var body = Body(post.Body);
        if (body is null) return WriteResults.Fail<ChatMessage>(Invalid($"Write 1 to {MaxBodyLength} characters."));
        if (PhotoProblem(post.Photos, 0) is { } photoProblem) return WriteResults.Fail<ChatMessage>(photoProblem);

        var (thread, problem) = await ThreadForAsync(place, post.ThreadKey, post.Kind, ct);
        if (thread is null) return WriteResults.Fail<ChatMessage>(problem!);
        if (await NotAllowedAsync(uid, place, thread, post.Kind, parent: null, ct) is { } denied) return WriteResults.Fail<ChatMessage>(denied);

        var entity = new Post { ThreadId = thread.Id, PlaceId = place.Id, UserId = uid, Kind = post.Kind, Body = body };
        return await SaveNewAsync(entity, post.Photos, PlaceEventKind.PostAdded, ct);
    }

    public async Task<WriteResult<ChatMessage>> ReplyAsync(NewReply reply, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reply);
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<ChatMessage>(Gate.SignIn);
        Gate.Fresh(db);
        var parent = await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == reply.ParentId && p.DeletedAt == null, ct);
        var place = parent is null ? null : await Gate.PlaceAsync(db, uid, parent.PlaceId, ct);
        if (parent is null || place is null) return WriteResults.Fail<ChatMessage>(Gate.Missing);
        if (await Gate.TakePartAsync(db, uid, place, ct) is { } blocked) return WriteResults.Fail<ChatMessage>(blocked);
        if (parent.ParentId is not null) return WriteResults.Fail<ChatMessage>(Invalid("Replies go one level deep. Reply to the original message."));

        var body = Body(reply.Body);
        if (body is null) return WriteResults.Fail<ChatMessage>(Invalid($"Write 1 to {MaxBodyLength} characters."));
        if (PhotoProblem(reply.Photos, 0) is { } photoProblem) return WriteResults.Fail<ChatMessage>(photoProblem);

        var parentThread = await db.Threads.AsNoTracking().FirstAsync(t => t.Id == parent.ThreadId, ct);
        if (await NotAllowedAsync(uid, place, parentThread, PostKind.Comment, parent, ct) is { } denied) return WriteResults.Fail<ChatMessage>(denied);

        var entity = new Post { ThreadId = parent.ThreadId, PlaceId = place.Id, UserId = uid, ParentId = parent.Id, Kind = PostKind.Comment, Body = body };
        return await SaveNewAsync(entity, reply.Photos, PlaceEventKind.PostAdded, ct);
    }

    public async Task<WriteResult<ChatMessage>> SaveReviewAsync(NewReview review, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<ChatMessage>(Gate.SignIn);
        Gate.Fresh(db);
        var place = await Gate.PlaceAsync(db, uid, review.PlaceId, ct);
        if (place is null) return WriteResults.Fail<ChatMessage>(Gate.Missing);
        if (await Gate.TakePartAsync(db, uid, place, ct) is { } blocked) return WriteResults.Fail<ChatMessage>(blocked);
        if (review.Rating is < 1 or > 5) return WriteResults.Fail<ChatMessage>(Invalid("Rate from 1 to 5 stars."));
        var body = (review.Body ?? "").Trim();
        if (body.Length > MaxBodyLength) return WriteResults.Fail<ChatMessage>(Invalid($"A review can be up to {MaxBodyLength} characters."));

        for (var attempt = 0; ; attempt++)
        {
            var existing = await db.Posts.Include(p => p.Photos)
                .FirstOrDefaultAsync(p => p.PlaceId == place.Id && p.UserId == uid && p.Kind == PostKind.Review && p.ParentId == null && p.DeletedAt == null, ct);
            if (PhotoProblem(review.Photos, existing?.Photos.Count ?? 0) is { } photoProblem) return WriteResults.Fail<ChatMessage>(photoProblem);

            if (existing is not null)
            {
                existing.Rating = review.Rating;
                existing.Body = body;
                existing.EditedAt = DateTimeOffset.UtcNow;
                return await SaveEditedAsync(existing, review.Photos, ct);
            }

            var threadKey = place.Kind == PlaceKind.Project ? TopicKeys.Reviews : "main";
            var thread = await db.Threads.FirstOrDefaultAsync(t => t.PlaceId == place.Id && t.Key == threadKey, ct);
            if (thread is null) return WriteResults.Fail<ChatMessage>(Gate.Missing);
            // Editing your own review is always fine; writing a first one follows the policy.
            if (await NotAllowedAsync(uid, place, thread, PostKind.Review, parent: null, ct) is { } denied) return WriteResults.Fail<ChatMessage>(denied);
            var entity = new Post { ThreadId = thread.Id, PlaceId = place.Id, UserId = uid, Kind = PostKind.Review, Rating = review.Rating, Body = body };
            try
            {
                return await SaveNewAsync(entity, review.Photos, PlaceEventKind.PostAdded, ct);
            }
            catch (DbUpdateException) when (attempt == 0)
            {
                // Two reviews at once: the other one won the unique index, so this one becomes an edit of it.
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<WriteResult> EditAsync(long postId, string body, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        Gate.Fresh(db);
        var (post, place, fail) = await OwnPostAsync(uid, postId, ct);
        if (fail is not null || post is null || place is null) return fail!;
        if (await Gate.TakePartAsync(db, uid, place, ct) is { } blocked) return blocked;
        if (post.Kind == PostKind.Review) return Invalid("Edit a review from the review form, to keep its rating.");
        if (post.Kind == PostKind.Poll) return Invalid("A poll's question can't change once people may have voted.");
        if (post.Kind == PostKind.Petition) return Invalid("A petition's card follows the petition. Post an update on the petition instead.");
        var text = Body(body);
        if (text is null) return Invalid($"Write 1 to {MaxBodyLength} characters.");
        post.Body = text;
        post.EditedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        events.Publish(new PlaceEvent(PlaceEventKind.PostEdited, post.PlaceId, post.Id));
        return WriteResults.Ok;
    }

    public async Task<WriteResult> DeleteAsync(long postId, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        Gate.Fresh(db);
        var (post, place, fail) = await OwnPostAsync(uid, postId, ct);
        if (fail is not null || post is null || place is null) return fail!;
        if (!place.IsPublished) return Gate.Closed;
        // The card goes with its petition (closing keeps it, a moderator's removal deletes it): never on its own, which would orphan the petition's discussion.
        if (post.Kind == PostKind.Petition) return Invalid("A petition's card stays while the petition is on the Board. Close the petition instead.");
        post.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        events.Publish(new PlaceEvent(PlaceEventKind.PostDeleted, post.PlaceId, post.Id));
        return WriteResults.Ok;
    }

    /// <summary>A live message of a page the member can see, when it is theirs. Someone else's message: Forbidden.</summary>
    private async Task<(Post? Post, Place? Place, WriteResult? Fail)> OwnPostAsync(long uid, long postId, CancellationToken ct)
    {
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == postId && p.DeletedAt == null, ct);
        var place = post is null ? null : await Gate.PlaceAsync(db, uid, post.PlaceId, ct);
        if (post is null || place is null) return (null, null, Gate.Missing);
        if (post.UserId != uid) return (null, null, new WriteResult(WriteStatus.Forbidden, "You can only change your own messages."));
        return (post, place, null);
    }

    public async Task<WriteResult<ReactionState>> ToggleReactionAsync(long postId, ReactionType type, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<ReactionState>(Gate.SignIn);
        if (!Enum.IsDefined(type)) return WriteResults.Fail<ReactionState>(WriteStatus.Invalid, "Unknown reaction.");
        Gate.Fresh(db);
        var post = await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == postId && p.DeletedAt == null, ct);
        var place = post is null ? null : await Gate.PlaceAsync(db, uid, post.PlaceId, ct);
        if (post is null || place is null) return WriteResults.Fail<ReactionState>(Gate.Missing);
        if (await Gate.TakePartAsync(db, uid, place, ct) is { } blocked) return WriteResults.Fail<ReactionState>(blocked);
        if (type == ReactionType.Join && post.Kind != PostKind.Deal)
            return WriteResults.Fail<ReactionState>(WriteStatus.Invalid, "\"I'm in\" is for group deals.");

        var removed = await db.Reactions.Where(r => r.PostId == postId && r.UserId == uid && r.Type == type).ExecuteDeleteAsync(ct);
        var active = removed == 0;
        if (active)
        {
            try
            {
                db.Reactions.Add(new Reaction { PostId = postId, UserId = uid, Type = type });
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Pressed twice at once: the other press already switched it on.
                db.ChangeTracker.Clear();
            }
        }
        var count = await db.Reactions.CountAsync(r => r.PostId == postId && r.Type == type, ct);
        events.Publish(new PlaceEvent(PlaceEventKind.ReactionChanged, post.PlaceId, postId));
        return WriteResults.Success(new ReactionState(type, active, count));
    }

    public async Task<WriteResult<ChatMessage>> CreatePollAsync(NewPoll poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        if (await me.GetUserIdAsync() is not { } uid) return WriteResults.Fail<ChatMessage>(Gate.SignIn);
        Gate.Fresh(db);
        var place = await Gate.PlaceAsync(db, uid, poll.PlaceId, ct);
        if (place is null) return WriteResults.Fail<ChatMessage>(Gate.Missing);
        if (await Gate.TakePartAsync(db, uid, place, ct) is { } blocked) return WriteResults.Fail<ChatMessage>(blocked);

        var question = (poll.Question ?? "").Trim();
        if (question.Length is 0 or > MaxQuestionLength) return WriteResults.Fail<ChatMessage>(Invalid($"Ask in 1 to {MaxQuestionLength} characters."));
        var options = (poll.Options ?? []).Select(o => (o ?? "").Trim()).ToList();
        if (options.Count is < 2 or > MaxPollOptions) return WriteResults.Fail<ChatMessage>(Invalid($"Give 2 to {MaxPollOptions} options."));
        if (options.Any(o => o.Length is 0 or > MaxOptionLength)) return WriteResults.Fail<ChatMessage>(Invalid($"Each option can be 1 to {MaxOptionLength} characters."));
        if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count) return WriteResults.Fail<ChatMessage>(Invalid("Options must differ from each other."));
        if (poll.ClosesAt is { } closes && closes <= DateTimeOffset.UtcNow) return WriteResults.Fail<ChatMessage>(Invalid("The closing time must be in the future."));

        var (thread, problem) = await ThreadForAsync(place, poll.ThreadKey, PostKind.Poll, ct);
        if (thread is null) return WriteResults.Fail<ChatMessage>(problem!);
        if (await NotAllowedAsync(uid, place, thread, PostKind.Poll, parent: null, ct) is { } denied) return WriteResults.Fail<ChatMessage>(denied);

        var entity = new Post { ThreadId = thread.Id, PlaceId = place.Id, UserId = uid, Kind = PostKind.Poll, Body = question };
        // Npgsql only writes a UTC offset to timestamptz; the browser sends local time (+05:30).
        entity.Poll = new Poll { AllowMultiple = poll.AllowMultiple, ClosesAt = poll.ClosesAt?.ToUniversalTime(), ShowResultsBeforeVote = poll.ShowResultsBeforeVote };
        for (var i = 0; i < options.Count; i++) entity.Poll.Options.Add(new PollOption { Text = options[i], Sort = i });
        return await SaveNewAsync(entity, null, PlaceEventKind.PostAdded, ct);
    }

    public async Task<WriteResult> VoteAsync(long postId, IReadOnlyCollection<long> optionIds, CancellationToken ct = default)
    {
        if (await me.GetUserIdAsync() is not { } uid) return Gate.SignIn;
        Gate.Fresh(db);
        // The poll's page must be visible to the voter too (a private page of someone else is "not found").
        var placeId = await db.Posts.Where(p => p.Id == postId).Select(p => (long?)p.PlaceId).SingleOrDefaultAsync(ct);
        if (placeId is null || await Gate.PlaceAsync(db, uid, placeId.Value, ct) is null) return Gate.Missing;
        var result = await new PollService(db, events).VoteAsync(uid, postId, optionIds, DateTimeOffset.UtcNow, ct);
        return result switch
        {
            VoteResult.Recorded => WriteResults.Ok,
            VoteResult.NotMember => Gate.NeedMembership,
            VoteResult.Closed => Invalid("This poll has closed."),
            VoteResult.InvalidChoice => Invalid("Pick an option from the poll."),
            _ => Gate.Missing,
        };
    }

    // ---------- helpers ----------

    private static string? Body(string? text)
    {
        var body = (text ?? "").Trim();
        return body.Length is 0 or > MaxBodyLength ? null : body;
    }

    private static WriteResult? PhotoProblem(IReadOnlyList<PhotoUpload>? photos, int already)
    {
        if (photos is null) return null;
        if (already + photos.Count > MaxPhotosPerPost) return Invalid($"A message can have up to {MaxPhotosPerPost} photos.");
        return photos.Any(p => p.Caption.Length > 120) ? Invalid("Captions can be up to 120 characters.") : null;
    }

    /// <summary>
    /// The posting policy for a message in a project topic; null when it is allowed (always on a home page). Post allows everything;
    /// Ask allows a top-level <see cref="PostKind.Question"/> and a reply under a question the member asked themselves; Read allows
    /// nothing. The Residents topic is closed to everyone until the project is ready to move or a moderator turned it on.
    /// </summary>
    private async Task<WriteResult?> NotAllowedAsync(long uid, Place place, DiscussionThread thread, PostKind kind, Post? parent, CancellationToken ct)
    {
        if (place.Kind != PlaceKind.Project) return null;
        if (thread.Key == TopicKeys.Residents && !place.ResidentsOpen) return new WriteResult(WriteStatus.Forbidden, "Residents opens once the project is ready to move.");
        var role = (await Gate.MembershipAsync(db, uid, place.Id, ct))?.Role;
        if (role is null) return Gate.NeedMembership;
        var permission = await policy.PermissionAsync(place.Id, thread.Key, role.Value, ct);
        var ask = parent is null ? kind == PostKind.Question : parent.Kind == PostKind.Question && parent.UserId == uid;
        return permission switch
        {
            TopicAccess.Post => null,
            TopicAccess.Ask when ask => null,
            TopicAccess.Ask => new WriteResult(WriteStatus.Forbidden, parent is null
                ? $"You can ask questions in {thread.Title}, but not post other messages."
                : $"In {thread.Title} you can reply under your own questions only."),
            _ => new WriteResult(WriteStatus.Forbidden, $"{thread.Title} is read only for your role."),
        };
    }

    /// <summary>The thread a new top-level message goes in, or why it can't.</summary>
    private async Task<(DiscussionThread? Thread, WriteResult? Problem)> ThreadForAsync(Place place, string? key, PostKind kind, CancellationToken ct)
    {
        string threadKey;
        if (place.Kind == PlaceKind.Property)
        {
            if (kind != PostKind.Poll && !PropertyKinds.Contains(kind)) return (null, Invalid("Post a comment, question or update on a home."));
            threadKey = "main";
        }
        else
        {
            threadKey = key ?? "";
            if (threadKey == "reviews") return (null, Invalid("Reviews are written with the review form."));
            if (kind == PostKind.Petition) return (null, Invalid("Start a petition from the Board."));
            if (kind is not (PostKind.Comment or PostKind.Question or PostKind.Deal or PostKind.Poll)) return (null, Invalid("That kind of message isn't allowed here."));
            if (kind == PostKind.Deal && threadKey != "deals") return (null, Invalid("Group deals go in the Group deals topic."));
        }
        var thread = await db.Threads.FirstOrDefaultAsync(t => t.PlaceId == place.Id && t.Key == threadKey, ct);
        return thread is null ? (null, Invalid("Pick a topic.")) : (thread, null);
    }

    private async Task<WriteResult<ChatMessage>> SaveNewAsync(Post entity, IReadOnlyList<PhotoUpload>? photos, PlaceEventKind kind, CancellationToken ct)
    {
        var saved = await AttachPhotosAsync(entity, photos, ct);
        if (saved.Fail is not null) return WriteResults.Fail<ChatMessage>(saved.Fail);
        db.Posts.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            foreach (var url in saved.Urls) media.Delete(url);
            throw;
        }
        events.Publish(new PlaceEvent(kind, entity.PlaceId, entity.Id));
        return await ReturnAsync(entity, ct);
    }

    private async Task<WriteResult<ChatMessage>> SaveEditedAsync(Post entity, IReadOnlyList<PhotoUpload>? photos, CancellationToken ct)
    {
        var saved = await AttachPhotosAsync(entity, photos, ct);
        if (saved.Fail is not null) return WriteResults.Fail<ChatMessage>(saved.Fail);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            foreach (var url in saved.Urls) media.Delete(url);
            throw;
        }
        events.Publish(new PlaceEvent(PlaceEventKind.PostEdited, entity.PlaceId, entity.Id));
        return await ReturnAsync(entity, ct);
    }

    private async Task<WriteResult<ChatMessage>> ReturnAsync(Post entity, CancellationToken ct)
    {
        var message = await places.GetMessageAsync(entity.PlaceId, entity.Id, ct);
        return message is null ? WriteResults.Fail<ChatMessage>(Gate.Missing) : WriteResults.Success(message);
    }

    /// <summary>Stores the photos (public: they sit in a chat anyone may read) and adds them to the message.</summary>
    private async Task<(List<string> Urls, WriteResult? Fail)> AttachPhotosAsync(Post entity, IReadOnlyList<PhotoUpload>? photos, CancellationToken ct)
    {
        var urls = new List<string>();
        if (photos is null) return (urls, null);
        var sort = entity.Photos.Count;
        foreach (var photo in photos)
        {
            try
            {
                // A review saved again after losing the race to the unique index reads the same uploads a second time.
                if (photo.Content.CanSeek) photo.Content.Position = 0;
                var url = await media.SaveAsync(photo.Content, ct);
                urls.Add(url);
                entity.Photos.Add(new PostPhoto { Url = url, Caption = photo.Caption.Trim(), Sort = sort++ });
            }
            catch (InvalidDataException ex)
            {
                foreach (var done in urls) media.Delete(done);
                foreach (var added in entity.Photos.Where(p => urls.Contains(p.Url)).ToList()) entity.Photos.Remove(added);
                return (urls, Invalid(ex.Message));
            }
        }
        return (urls, null);
    }
}
