using HouseChat.Data;
using HouseChat.Domain;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Web.Services;

public enum VoteResult { Recorded, NotFound, Closed, InvalidChoice }

/// <summary>Casts and changes votes on a poll. Votes are replaced as a set, so a person never has two sets.</summary>
public sealed class PollService(HouseChatDb db)
{
    /// <param name="postId">The poll's message (a poll's id is its post id).</param>
    /// <param name="optionIds">The options chosen. Several are allowed only when the poll allows several answers.</param>
    public async Task<VoteResult> VoteAsync(long userId, long postId, IReadOnlyCollection<long> optionIds, DateTimeOffset now, CancellationToken ct = default)
    {
        var poll = await db.Polls.Include(p => p.Options)
            .SingleOrDefaultAsync(p => p.PostId == postId, ct);
        if (poll is null) return VoteResult.NotFound;

        var deleted = await db.Posts.AnyAsync(p => p.Id == postId && p.DeletedAt != null, ct);
        if (deleted) return VoteResult.NotFound;
        if (poll.ClosesAt is { } closes && closes <= now) return VoteResult.Closed;

        var choices = optionIds.Distinct().ToList();
        var known = poll.Options.Select(o => o.Id).ToHashSet();
        if (choices.Count == 0 || (!poll.AllowMultiple && choices.Count > 1) || choices.Any(c => !known.Contains(c)))
            return VoteResult.InvalidChoice;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.PollVotes.Where(v => v.PollId == postId && v.UserId == userId).ExecuteDeleteAsync(ct);
        db.PollVotes.AddRange(choices.Select(c => new PollVote { PollId = postId, OptionId = c, UserId = userId, CreatedAt = now }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return VoteResult.Recorded;
    }
}
