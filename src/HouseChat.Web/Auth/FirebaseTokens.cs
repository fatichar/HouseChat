using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace HouseChat.Web.Auth;

/// <summary>Who a valid Firebase ID token says the person is.</summary>
public sealed record FirebaseIdentity(string Uid, string? Email, bool EmailVerified, string? Name, string? Picture);

/// <summary>
/// Verifies Firebase ID tokens the browser obtained with Google sign-in. Firebase is only the identity
/// provider: once verified we issue our own cookie. Uses Firebase's public signing keys (OpenID discovery),
/// so the server needs no Firebase secret.
/// </summary>
public sealed class FirebaseTokens
{
    private readonly FirebaseOptions _options;
    private readonly ConfigurationManager<OpenIdConnectConfiguration>? _config;
    private readonly JsonWebTokenHandler _handler = new();

    public FirebaseTokens(IOptions<AuthOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Firebase;
        if (_options.ProjectId.Length > 0)
            _config = new ConfigurationManager<OpenIdConnectConfiguration>(
                $"https://securetoken.google.com/{_options.ProjectId}/.well-known/openid-configuration",
                new OpenIdConnectConfigurationRetriever());
    }

    /// <summary>The identity in the token, or null if it is invalid, expired, or for another Firebase project.</summary>
    public async Task<FirebaseIdentity?> VerifyAsync(string idToken, CancellationToken ct = default)
    {
        if (_config is null || string.IsNullOrWhiteSpace(idToken)) return null;
        var oidc = await _config.GetConfigurationAsync(ct);
        var result = await _handler.ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidIssuer = $"https://securetoken.google.com/{_options.ProjectId}",
            ValidAudience = _options.ProjectId,
            IssuerSigningKeys = oidc.SigningKeys,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
        });
        if (!result.IsValid) return null;

        string? Claim(string type) => result.Claims.TryGetValue(type, out var v) ? v?.ToString() : null;
        var uid = Claim("sub");
        if (string.IsNullOrEmpty(uid)) return null;
        return new FirebaseIdentity(
            uid,
            Claim("email"),
            string.Equals(Claim("email_verified"), "true", StringComparison.OrdinalIgnoreCase),
            Claim("name"),
            Claim("picture"));
    }
}
