namespace HouseChat.Ui.Services;

/// <summary>
/// The signed-in member, as the services see them. Every service takes the user from here and never from an
/// argument, so a client cannot act as someone else. The web host reads it from the auth cookie, in static
/// rendering and inside an interactive circuit alike; MAUI will read it from its bearer token.
/// </summary>
public interface ICurrentUser
{
    /// <summary>The local user id (users.id), or null when nobody is signed in.</summary>
    ValueTask<long?> GetUserIdAsync();
}
