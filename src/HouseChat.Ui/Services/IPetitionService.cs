using HouseChat.Domain;

namespace HouseChat.Ui.Services;

/// <summary>
/// Petitions on a project's Board (section 3.5). Reads work signed out (counts only); writes act for the signed-in member and
/// check everything here. A flat number is never in any model of this interface: the only place one leaves the server is the
/// organiser's CSV (<see cref="ExportCsvAsync"/>), and only for signers who ticked "include my flat number".
/// A petition whose closing date has passed closes itself the next time it is read or signed.
/// </summary>
public interface IPetitionService
{
    /// <summary>What the "Start a petition" sheet offers this member on this project: whether they may, and who they may let sign.</summary>
    Task<PetitionStartOptions> GetStartOptionsAsync(long projectId, CancellationToken ct = default);

    /// <summary>
    /// Opens a petition and posts its card (Kind = Petition, with <see cref="ChatMessage.Petition"/>) in the topic. Needs a
    /// membership of the project and a role the policy lets start petitions. Title 1 to 120, body 1 to 4000, addressed to 1 to 120,
    /// closing date in the future if given, 1 or more sign roles from <see cref="PetitionStartOptions.SignRoles"/>.
    /// </summary>
    Task<WriteResult<PetitionDetail>> CreateAsync(NewPetition petition, CancellationToken ct = default);

    /// <summary>Open petitions (nearest closing date first, then those with none), then the most recently closed with their outcome. Removed ones never show.</summary>
    Task<PetitionBoard> GetBoardAsync(long projectId, CancellationToken ct = default);

    /// <summary>One petition, or null when it doesn't exist, was removed, or its project isn't visible. Signer names only for members of the project.</summary>
    Task<PetitionDetail?> GetAsync(long petitionId, CancellationToken ct = default);

    /// <summary>Signs as yourself: a member of the project in a role the petition is open to, a real name (2 to 80 characters) and the confirmation tick.</summary>
    Task<WriteResult<PetitionDetail>> SignAsync(long petitionId, SignPetition sign, CancellationToken ct = default);

    /// <summary>Takes your signature back while the petition is open.</summary>
    Task<WriteResult<PetitionDetail>> WithdrawAsync(long petitionId, CancellationToken ct = default);

    /// <summary>The organiser posts a short status update (1 to 500 characters), on an open or closed petition.</summary>
    Task<WriteResult<PetitionUpdateView>> PostUpdateAsync(long petitionId, string body, CancellationToken ct = default);

    /// <summary>The organiser (or a moderator) closes it with an outcome ("Sent to builder on 2 Dec"; required, up to 200 characters, optional for a moderator).</summary>
    Task<WriteResult> CloseAsync(long petitionId, string? outcome, CancellationToken ct = default);

    /// <summary>Moderators only: takes a petition off the Board and removes its card from the chat.</summary>
    Task<WriteResult> RemoveAsync(long petitionId, CancellationToken ct = default);

    /// <summary>The signature list as a CSV, for the organiser only (null for anyone else, or when it doesn't exist).</summary>
    Task<PetitionExport?> ExportCsvAsync(long petitionId, CancellationToken ct = default);
}
