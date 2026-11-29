namespace HouseChat.Web.Auth;

/// <summary>"Auth" configuration section. Firebase values are public web config, not secrets.</summary>
public sealed class AuthOptions
{
    public FirebaseOptions Firebase { get; set; } = new();

    /// <summary>
    /// Google account emails that are moderators. Set on the server (Auth__Moderators__0=...), never in the repo.
    /// Checked at every sign-in against Firebase's verified email.
    /// </summary>
    public List<string> Moderators { get; set; } = [];

    /// <summary>Development only: a one-click "sign in as moderator" for testing without Firebase. Ignored outside Development.</summary>
    public bool DevSignIn { get; set; }

    public bool IsModerator(string? email, bool emailVerified) =>
        emailVerified && !string.IsNullOrWhiteSpace(email) &&
        Moderators.Any(m => string.Equals(m.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase));
}

public sealed class FirebaseOptions
{
    public string ProjectId { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string AuthDomain { get; set; } = "";
    public bool IsConfigured => ProjectId.Length > 0 && ApiKey.Length > 0 && AuthDomain.Length > 0;
}
