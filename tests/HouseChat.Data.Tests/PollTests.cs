using HouseChat.Domain;
using HouseChat.Ui.Services;
using HouseChat.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace HouseChat.Data.Tests;

public partial class PollTests(SampleFixture fx) : IClassFixture<SampleFixture>
{
    private const string SamplePlaceSlug = "riverstone-heights-kharadi";
    private static int _seq;

    private static async Task<User> NewVoterAsync(HouseChatDb db)
    {
        var n = Interlocked.Increment(ref _seq);
        var user = new User { FirebaseUid = $"test:poll-voter-{n}-{Guid.NewGuid():N}", Handle = $"pollvoter{n}-{Guid.NewGuid():N}"[..20], DisplayName = $"Voter {n}" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        // Only members of the page take part in its polls.
        var placeId = await db.Places.Where(p => p.PublicSlug == SamplePlaceSlug).Select(p => p.Id).SingleAsync();
        db.Memberships.Add(new Membership { UserId = user.Id, PlaceId = placeId, Role = MembershipRole.Prospect });
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>A poll message in the place's House hunters topic, with options in the given order.</summary>
    private static async Task<long> NewPollAsync(HouseChatDb db, Place place, User author, bool multi, DateTimeOffset? closesAt, bool showBefore, params string[] options)
    {
        var thread = await db.Threads.SingleAsync(t => t.PlaceId == place.Id && t.Key == "house-hunters");
        var post = new Post { ThreadId = thread.Id, PlaceId = place.Id, UserId = author.Id, Kind = PostKind.Poll, Body = "A question?" };
        post.Poll = new Poll { AllowMultiple = multi, ClosesAt = closesAt, ShowResultsBeforeVote = showBefore };
        for (var i = 0; i < options.Length; i++) post.Poll.Options.Add(new PollOption { Text = options[i], Sort = i });
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post.Id;
    }

    private static async Task<Place> PlaceAsync(HouseChatDb db) =>
        await db.Places.SingleAsync(p => p.PublicSlug == SamplePlaceSlug);

    private static async Task<PollView> ChatPollAsync(HouseChatDb db, Place place, long postId)
    {
        var chat = await new PlaceService(db).GetChatAsync(place.Id, "house-hunters");
        return chat.Single(m => m.Id == postId).Poll ?? throw new InvalidOperationException("Not a poll");
    }

    [Fact]
    public async Task Sample_poll_shows_its_tallies_and_options_in_order()
    {
        await using var db = fx.Pg.NewDb();
        var place = await PlaceAsync(db);
        var msg = (await new PlaceService(db).GetChatAsync(place.Id, "house-hunters")).Single(m => m.Body.StartsWith("Which slot", StringComparison.Ordinal));
        Assert.NotNull(msg.Poll);
        Assert.False(msg.Poll!.AllowMultiple);
        Assert.Equal(["Saturday morning", "Sunday morning", "Weekday evening"], msg.Poll.Options.Select(o => o.Text));
        Assert.Equal([3, 1, 1], msg.Poll.Options.Select(o => o.Votes));
        Assert.Equal(5, msg.Poll.TotalVotes);
        Assert.False(msg.Poll.Closed);
    }

    [Fact]
    public async Task Tallies_stay_hidden_until_voting_when_the_poll_hides_them()
    {
        await using var db = fx.Pg.NewDb();
        var place = await PlaceAsync(db);
        var author = await NewVoterAsync(db);
        var postId = await NewPollAsync(db, place, author, multi: false, closesAt: null, showBefore: false, "Yes", "No");

        var poll = await ChatPollAsync(db, place, postId);
        Assert.All(poll.Options, o => Assert.Null(o.Votes));
        Assert.Null(poll.TotalVotes);
    }

    [Fact]
    public async Task A_single_choice_vote_replaces_the_previous_choice()
    {
        await using var db = fx.Pg.NewDb();
        var place = await PlaceAsync(db);
        var author = await NewVoterAsync(db);
        var voter = await NewVoterAsync(db);
        var postId = await NewPollAsync(db, place, author, multi: false, closesAt: null, showBefore: true, "Yes", "No");
        var (yes, no) = await OptionIdsAsync(db, postId);
        var svc = new PollService(db);

        Assert.Equal(VoteResult.Recorded, await svc.VoteAsync(voter.Id, postId, [yes], DateTimeOffset.UtcNow));
        Assert.Equal(VoteResult.Recorded, await svc.VoteAsync(voter.Id, postId, [no], DateTimeOffset.UtcNow));

        Assert.Equal(1, await db.PollVotes.CountAsync(v => v.PollId == postId && v.UserId == voter.Id));
        var poll = await ChatPollAsync(db, place, postId);
        Assert.Equal([0, 1], poll.Options.Select(o => o.Votes));
    }

    [Fact]
    public async Task A_single_choice_poll_refuses_more_than_one_option()
    {
        await using var db = fx.Pg.NewDb();
        var place = await PlaceAsync(db);
        var author = await NewVoterAsync(db);
        var voter = await NewVoterAsync(db);
        var postId = await NewPollAsync(db, place, author, multi: false, closesAt: null, showBefore: true, "Yes", "No");
        var (yes, no) = await OptionIdsAsync(db, postId);

        Assert.Equal(VoteResult.InvalidChoice, await new PollService(db).VoteAsync(voter.Id, postId, [yes, no], DateTimeOffset.UtcNow));
        Assert.False(await db.PollVotes.AnyAsync(v => v.PollId == postId && v.UserId == voter.Id));
    }

    [Fact]
    public async Task A_multi_choice_poll_records_every_option_chosen()
    {
        await using var db = fx.Pg.NewDb();
        var place = await PlaceAsync(db);
        var author = await NewVoterAsync(db);
        var voter = await NewVoterAsync(db);
        var postId = await NewPollAsync(db, place, author, multi: true, closesAt: null, showBefore: true, "Pool", "Gym", "Clubhouse");
        var ids = (await db.PollOptions.Where(o => o.PollId == postId).OrderBy(o => o.Sort).Select(o => o.Id).ToListAsync());

        Assert.Equal(VoteResult.Recorded, await new PollService(db).VoteAsync(voter.Id, postId, [ids[0], ids[2]], DateTimeOffset.UtcNow));

        Assert.Equal(2, await db.PollVotes.CountAsync(v => v.PollId == postId && v.UserId == voter.Id));
        var poll = await ChatPollAsync(db, place, postId);
        Assert.Equal([1, 0, 1], poll.Options.Select(o => o.Votes));
    }

    [Fact]
    public async Task A_closed_poll_takes_no_votes_and_shows_its_result()
    {
        await using var db = fx.Pg.NewDb();
        var place = await PlaceAsync(db);
        var author = await NewVoterAsync(db);
        var voter = await NewVoterAsync(db);
        var postId = await NewPollAsync(db, place, author, multi: false, closesAt: DateTimeOffset.UtcNow.AddMinutes(-1), showBefore: false, "Yes", "No");
        var (yes, _) = await OptionIdsAsync(db, postId);

        Assert.Equal(VoteResult.Closed, await new PollService(db).VoteAsync(voter.Id, postId, [yes], DateTimeOffset.UtcNow));

        var poll = await ChatPollAsync(db, place, postId);
        Assert.True(poll.Closed);
        Assert.Equal(0, poll.TotalVotes);
    }

    [Fact]
    public async Task An_option_from_another_poll_is_refused()
    {
        await using var db = fx.Pg.NewDb();
        var place = await PlaceAsync(db);
        var author = await NewVoterAsync(db);
        var voter = await NewVoterAsync(db);
        var first = await NewPollAsync(db, place, author, multi: false, closesAt: null, showBefore: true, "A", "B");
        var second = await NewPollAsync(db, place, author, multi: false, closesAt: null, showBefore: true, "C", "D");
        var (foreign, _) = await OptionIdsAsync(db, second);

        Assert.Equal(VoteResult.InvalidChoice, await new PollService(db).VoteAsync(voter.Id, first, [foreign], DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task Voting_on_a_missing_poll_is_not_found()
    {
        await using var db = fx.Pg.NewDb();
        var voter = await NewVoterAsync(db);
        Assert.Equal(VoteResult.NotFound, await new PollService(db).VoteAsync(voter.Id, -1, [1], DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task Only_members_of_the_page_can_vote()
    {
        await using var db = fx.Pg.NewDb();
        var place = await PlaceAsync(db);
        var author = await NewVoterAsync(db);
        var outsider = await NewVoterAsync(db);
        await db.Memberships.Where(m => m.UserId == outsider.Id).ExecuteDeleteAsync();
        var postId = await NewPollAsync(db, place, author, multi: false, closesAt: null, showBefore: true, "Yes", "No");
        var (yes, _) = await OptionIdsAsync(db, postId);

        Assert.Equal(VoteResult.NotMember, await new PollService(db).VoteAsync(outsider.Id, postId, [yes], DateTimeOffset.UtcNow));
        Assert.False(await db.PollVotes.AnyAsync(v => v.UserId == outsider.Id));
    }

    private static async Task<(long First, long Second)> OptionIdsAsync(HouseChatDb db, long postId)
    {
        var ids = await db.PollOptions.Where(o => o.PollId == postId).OrderBy(o => o.Sort).Select(o => o.Id).ToListAsync();
        return (ids[0], ids[1]);
    }
}
