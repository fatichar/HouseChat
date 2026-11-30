using System.Globalization;
using System.Security.Claims;
using HouseChat.Ui;
using HouseChat.Ui.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace HouseChat.Web.Services;

/// <summary>
/// The signed-in member from our auth cookie. In a Razor component (static rendering or an interactive circuit) it reads
/// the component auth state; elsewhere (minimal API endpoints) it reads <see cref="HttpContext.User"/>.
/// </summary>
public sealed class ClaimsCurrentUser(AuthenticationStateProvider auth, IHttpContextAccessor http) : ICurrentUser
{
    public async ValueTask<long?> GetUserIdAsync()
    {
        try
        {
#pragma warning disable BL0013 // read fresh on every call and never cached, so it can't go stale
            return FromPrincipal((await auth.GetAuthenticationStateAsync()).User);
#pragma warning restore BL0013
        }
        catch (InvalidOperationException)
        {
            // Not inside a component request (no authentication state was set): use the request's own user.
            return FromPrincipal(http.HttpContext?.User);
        }
    }

    /// <summary>The local user id in the principal's cookie claims, or null when signed out or the claim is malformed.</summary>
    public static long? FromPrincipal(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true
        && long.TryParse(user.FindFirstValue(HcClaims.UserId), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id : null;
}
