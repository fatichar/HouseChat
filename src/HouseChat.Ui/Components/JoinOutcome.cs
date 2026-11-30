using HouseChat.Ui.Services;

namespace HouseChat.Ui.Components;

/// <summary>What joining (or adding a unit) did, for the notice shown afterwards. <see cref="HomeTitle"/> is the home page's header text.</summary>
public sealed record JoinOutcome(JoinResult Result, string? HomeTitle);

/// <summary>The roles a member can pick, in the join sheet's order.</summary>
public static class Roles
{
    public static readonly Domain.MembershipRole[] All =
    [
        Domain.MembershipRole.Buyer, Domain.MembershipRole.Prospect, Domain.MembershipRole.Tenant,
        Domain.MembershipRole.BuilderRep, Domain.MembershipRole.Finance, Domain.MembershipRole.Broker,
    ];
}
