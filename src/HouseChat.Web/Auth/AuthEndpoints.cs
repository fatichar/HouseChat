using System.Globalization;
using System.Security.Claims;
using System.Text;
using HouseChat.Data;
using HouseChat.Domain;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using HouseChat.Ui;

namespace HouseChat.Web.Auth;

public sealed record SessionRequest(string IdToken);

/// <summary>
/// Sign-in endpoints. The browser signs in with Google through Firebase and posts the ID token here;
/// we verify it, create or update the member, and issue our own cookie. Email addresses are not stored:
/// they are only used, at sign-in, to decide who is a moderator.
/// </summary>
public static class AuthEndpoints
{
    public const string ClientHeader = "X-HouseChat";

    public static void MapAuthEndpoints(this WebApplication app)
    {
        // JSON plus a custom header: a cross-site form or script can't send this without a CORS preflight,
        // which we never allow, so it needs no antiforgery token.
        app.MapPost("/auth/session", async (SessionRequest body, HttpContext http, FirebaseTokens tokens,
            HouseChatDb db, IOptions<AuthOptions> options, CancellationToken ct) =>
        {
            if (!http.Request.Headers.ContainsKey(ClientHeader)) return Results.BadRequest();
            var identity = await tokens.VerifyAsync(body.IdToken, ct);
            if (identity is null) return Results.Unauthorized();

            var moderator = options.Value.IsModerator(identity.Email, identity.EmailVerified);
            var user = await UpsertAsync(db, identity.Uid, identity.Name ?? LocalPart(identity.Email), moderator, ct, identity.Picture);
            await SignInAsync(http, user);
            return Results.Ok(new { handle = user.Handle, moderator = user.IsModerator });
        });

        app.MapPost("/auth/signout", async (HttpContext http, IAntiforgery antiforgery) =>
        {
            await antiforgery.ValidateRequestAsync(http);
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/");
        });

        // Development only, and only when switched on: test the console without a Firebase project.
        if (app.Environment.IsDevelopment() && app.Services.GetRequiredService<IOptions<AuthOptions>>().Value.DevSignIn)
        {
            app.MapGet("/auth/dev", async (HttpContext http, HouseChatDb db, string? returnUrl, CancellationToken ct) =>
            {
                var user = await UpsertAsync(db, "dev:moderator", "Dev Moderator", moderator: true, ct);
                await SignInAsync(http, user);
                return Results.LocalRedirect(SafeReturn(returnUrl));
            });
        }
    }

    /// <summary>An absolute https URL of at most 1000 characters, or null.</summary>
    public static string? SafePicture(string? url) =>
        url is { Length: > 0 and <= 1000 } && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? url : null;

    public static string SafeReturn(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)
            ? returnUrl : "/";

    /// <summary>
    /// Finds or creates the member for a Firebase uid. Only a new member gets the name from sign-in; an existing member keeps
    /// whatever name they have (they may have edited it), so signing in again never overwrites it.
    /// </summary>
    public static async Task<User> UpsertAsync(HouseChatDb db, string uid, string? name, bool moderator, CancellationToken ct, string? picture = null)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.FirebaseUid == uid, ct);
        if (user is null)
        {
            var display = string.IsNullOrWhiteSpace(name) ? "Member" : name.Trim();
            user = new User { FirebaseUid = uid, DisplayName = display[..Math.Min(display.Length, 40)], Handle = await FreeHandleAsync(db, display, ct) };
            db.Users.Add(user);
        }
        user.IsModerator = moderator;
        // The Google profile picture is refreshed on every sign-in (it changes when they change it at Google). Only an
        // https URL is kept, since it is rendered as an <img src>.
        if (SafePicture(picture) is { } pic) user.AvatarUrl = pic;
        await db.SaveChangesAsync(ct);
        return user;
    }

    private static async Task SignInAsync(HttpContext http, User user)
    {
        var claims = new List<Claim>
        {
            new(HcClaims.UserId, user.Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, user.DisplayName),
            new(HcClaims.Handle, user.Handle),
        };
        if (user.IsModerator) claims.Add(new Claim(HcClaims.Moderator, "true"));
        if (SafePicture(user.AvatarUrl) is { } pic) claims.Add(new Claim(HcClaims.Picture, pic));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = true, AllowRefresh = true });
    }

    /// <summary>A starting handle from the name ("Anita Rao" → "anitarao"), made unique with a number. Members pick their own in M2.</summary>
    private static async Task<string> FreeHandleAsync(HouseChatDb db, string name, CancellationToken ct)
    {
        var sb = new StringBuilder();
        foreach (var c in name.Normalize(NormalizationForm.FormD).ToLowerInvariant())
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
        var stem = sb.Length >= 3 ? sb.ToString()[..Math.Min(sb.Length, 20)] : "member";
        var handle = stem;
        for (var n = 2; await db.Users.AnyAsync(u => u.Handle == handle, ct); n++) handle = $"{stem}{n}";
        return handle;
    }

    private static string? LocalPart(string? email) => email?.Split('@')[0];
}
