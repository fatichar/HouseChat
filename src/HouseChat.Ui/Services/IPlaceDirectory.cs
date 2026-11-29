namespace HouseChat.Ui.Services;

public sealed record DirectoryStats(int Localities, int Projects, int Properties, int Posts);

/// <summary>
/// UI components depend only on interfaces like this one. The web host implements it
/// against the database; the MAUI app (later) implements it over the HTTP API.
/// </summary>
public interface IPlaceDirectory
{
    Task<DirectoryStats> GetStatsAsync(CancellationToken ct = default);
}
