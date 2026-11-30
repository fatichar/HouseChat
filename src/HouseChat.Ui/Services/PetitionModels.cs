using HouseChat.Domain;

namespace HouseChat.Ui.Services;

// Models for petitions. None carries a flat number; tests serialise them to check that.

/// <summary>
/// Starting a petition. <see cref="ThreadKey"/> is the project topic whose chat gets the card (not "reviews").
/// <see cref="AllowedRoles"/> are who may sign, a subset of <see cref="PetitionStartOptions.SignRoles"/>.
/// </summary>
public sealed record NewPetition(
    long PlaceId,
    string ThreadKey,
    string Title,
    string Body,
    string AddressedTo,
    DateTimeOffset? ClosesAt,
    IReadOnlyList<MembershipRole> AllowedRoles);

/// <summary><see cref="CanStart"/> is false when the member isn't allowed (then the button is hidden). <see cref="SignRoles"/> are the roles the organiser may choose from.</summary>
public sealed record PetitionStartOptions(bool CanStart, IReadOnlyList<MembershipRole> SignRoles);

/// <summary>The signing sheet: a real name, the tick "This is my real name", and the optional "include my flat number in the organiser's export".</summary>
public sealed record SignPetition(string Name, bool ConfirmRealName, bool IncludeFlatNo = false);

/// <summary>How many signed. <see cref="FlatsCovered"/> counts distinct flats among signers with an accepted claim, so co-owners count once.</summary>
public sealed record PetitionCounts(int Total, IReadOnlyList<RoleCount> ByRole, int FlatsCovered);

/// <summary>A signer as members see them. <see cref="Tower"/> and <see cref="FloorBand"/> come from their flat claim (null when they have none); never the flat number.</summary>
public sealed record SignerView(string Name, MembershipRole Role, string? Tower, string? FloorBand, DateTimeOffset At);

public sealed record PetitionUpdateView(long Id, string Body, DateTimeOffset At);

/// <summary>A petition in a list: the Board, or the card in a chat.</summary>
public sealed record PetitionSummary(
    long Id,
    string Title,
    string AddressedTo,
    PetitionStatus Status,
    string? Outcome,
    DateTimeOffset? ClosesAt,
    DateTimeOffset? ClosedAt,
    int Signed,
    IReadOnlyList<MembershipRole> AllowedRoles,
    bool SignedByMe);

public sealed record PetitionBoard(IReadOnlyList<PetitionSummary> Open, IReadOnlyList<PetitionSummary> Closed);

/// <summary>
/// A petition page. <see cref="Signers"/> is null unless the viewer is a member of the project (everyone else sees <see cref="Counts"/> only).
/// <see cref="CanSign"/> is true when the viewer may sign now; <see cref="WhyNot"/> says why not otherwise (null when signed out or not a member:
/// the UI shows "Join to sign"). <see cref="HasFlat"/>: the viewer has an accepted flat claim in the project, so the signing sheet offers
/// "Include my flat number in the copy the organiser sends". <see cref="Discussion"/> links to the card's chat: "12 replies in Construction and handover".
/// </summary>
public sealed record PetitionDetail(
    long Id,
    long PlaceId,
    string PlaceSlug,
    string Title,
    string Body,
    string AddressedTo,
    string OrganiserName,
    PetitionStatus Status,
    string? Outcome,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosesAt,
    DateTimeOffset? ClosedAt,
    IReadOnlyList<MembershipRole> AllowedRoles,
    PetitionCounts Counts,
    IReadOnlyList<SignerView>? Signers,
    IReadOnlyList<PetitionUpdateView> Updates,
    PetitionDiscussion Discussion,
    bool IsMember,
    bool IsOrganiser,
    bool CanSign,
    string? WhyNot,
    MySignature? MySignature,
    bool CanManage,
    bool HasFlat = false);

public sealed record PetitionDiscussion(long PostId, string ThreadKey, string ThreadTitle, int Replies);

/// <summary>The viewer's own live signature. <see cref="FlatInExport"/>: they ticked "include my flat number" for the organiser's export (the number itself is never shown).</summary>
public sealed record MySignature(string Name, bool FlatInExport, DateTimeOffset At);

/// <summary>
/// The petition card in a chat message (see <see cref="ChatMessage.Petition"/>). <see cref="AllowedRoles"/> says who may sign ("Open to: owners of
/// flats"); <see cref="SignedByMe"/> is true when the signed-in viewer has a live signature on it.
/// </summary>
public sealed record PetitionCard(
    long PetitionId,
    string Title,
    string AddressedTo,
    PetitionStatus Status,
    string? Outcome,
    DateTimeOffset? ClosesAt,
    int Signed,
    IReadOnlyList<MembershipRole>? AllowedRoles = null,
    bool SignedByMe = false);

/// <summary>A download for the organiser. <see cref="Csv"/> is UTF-8 text with a header row.</summary>
public sealed record PetitionExport(string FileName, string Csv);
