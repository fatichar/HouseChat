using HouseChat.Data;
using HouseChat.Domain;
using HouseChat.Ui.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

/// <summary>
/// Casts and changes votes on a poll. Votes are replaced as a set, so a person never has two sets.
/// Only members of the poll's page can vote, and only while the page is published.
/// </summary>
public sealed class PollService(HouseChatDb db, IPlaceEvents? events = null)
{
    /// <param name="userId">The voter (taken from the signed-in user by the caller, never from the client).</param>
    /// <param name="postId">The poll's message (a poll's id is its post id).</param>
    /// <param name="optionIds">The options chosen. Several are allowed only when the poll allows several answers.</param>
    public async Task<VoteResult> VoteAsync(long userId, long postId, IReadOnlyCollection<long> optionIds, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(optionIds);
        var poll = await db.Polls.Include(p => p.Options)
            .SingleOrDefaultAsync(p => p.PostId == postId, ct);
        if (poll is null) return VoteResult.NotFound;

        var post = await db.Posts.Where(p => p.Id == postId)
            .Select(p => new { p.PlaceId, p.DeletedAt, Published = db.Places.Any(pl => pl.Id == p.PlaceId && pl.IsPublished && pl.MergedIntoId == null) })
            .SingleAsync(ct);
        if (post.DeletedAt is not null || !post.Published) return VoteResult.NotFound;
        if (!await db.Memberships.AnyAsync(m => m.PlaceId == post.PlaceId && m.UserId == userId, ct)) return VoteResult.NotMember;
        if (poll.ClosesAt is { } closes && closes <= now) return VoteResult.Closed;

        var choices = optionIds.Distinct().ToList();
        var known = poll.Options.Select(o => o.Id).ToHashSet();
        if (choices.Count == 0 || (!poll.AllowMultiple && choices.Count > 1) || choices.Any(c => !known.Contains(c)))
            return VoteResult.InvalidChoice;

        // The same member voting from two tabs at once can collide on the vote key; the second try replaces the first set.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.PollVotes.Where(v => v.PollId == postId && v.UserId == userId).ExecuteDeleteAsync(ct);
                db.PollVotes.AddRange(choices.Select(c => new PollVote { PollId = postId, OptionId = c, UserId = userId, CreatedAt = now }));
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                break;
            }
            catch (DbUpdateException) when (attempt == 0)
            {
                foreach (var added in db.ChangeTracker.Entries<PollVote>().Where(e => e.State == EntityState.Added).ToList())
                    added.State = EntityState.Detached;
            }
        }
        events?.Publish(new PlaceEvent(PlaceEventKind.PollVoted, post.PlaceId, postId));
        return VoteResult.Recorded;
    }
}
