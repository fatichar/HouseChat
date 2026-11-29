using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using HouseChat.Ui;

namespace HouseChat.Web.Admin;

/// <summary>"Admin" configuration section. The key is a secret: set Admin__ApiKey on the server, never in the repo.</summary>
public sealed class AdminOptions
{
    public string ApiKey { get; set; } = "";
}

/// <summary>
/// Lets scripts act as a moderator on /api/admin with "Authorization: Bearer &lt;key&gt;". Disabled while no key is configured.
/// The key is compared as SHA-256 digests in constant time.
/// </summary>
public sealed class ApiKeyAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AdminOptions> admin)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AdminApiKey";
    private readonly byte[] _expected = SHA256.HashData(Encoding.UTF8.GetBytes(admin.Value.ApiKey));
    private readonly bool _enabled = admin.Value.ApiKey.Length >= 32;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!_enabled) return Task.FromResult(AuthenticateResult.NoResult());
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return Task.FromResult(AuthenticateResult.NoResult());

        var given = SHA256.HashData(Encoding.UTF8.GetBytes(header["Bearer ".Length..].Trim()));
        if (!CryptographicOperations.FixedTimeEquals(given, _expected))
            return Task.FromResult(AuthenticateResult.Fail("Invalid API key."));

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "API key"), new Claim(HcClaims.Moderator, "true")], SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
