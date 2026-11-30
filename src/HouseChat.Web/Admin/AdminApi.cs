using HouseChat.Data.Seeding;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using HouseChat.Ui;

namespace HouseChat.Web.Admin;

/// <summary>
/// JSON API for moderators, for bulk work and scripts. Same sign-in cookie and Moderator policy as the console.
///   POST /api/admin/import          seed-format JSON (localities, projects, phases, facts, unitList/unitGenerators); existing rows are left alone
///   GET  /api/admin/rera/{reraId}   what MahaRERA's public list says about a RERA number
///   POST /api/admin/projects/{reraId}/photos   one JPEG/PNG (form field "file") plus optional "caption"
/// </summary>
public static class AdminApi
{
    public static void MapAdminApi(this WebApplication app)
    {
        // Browser moderators use the sign-in cookie; scripts send the admin API key as a Bearer token.
        var api = app.MapGroup("/api/admin").RequireAuthorization(new AuthorizeAttribute
        {
            Policy = HcClaims.ModeratorPolicy,
            AuthenticationSchemes = $"{CookieAuthenticationDefaults.AuthenticationScheme},{ApiKeyAuthHandler.SchemeName}",
        });

        api.MapPost("/import", async (SeedFile file, AdminService admin, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await admin.ImportAsync(file, ct));
            }
            catch (InvalidDataException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/projects/{reraId}/photos", async (string reraId, IFormFile file, string? caption,
            AdminService admin, MediaStore media, CancellationToken ct) =>
        {
            var placeId = await admin.ProjectIdForReraAsync(reraId, ct);
            if (placeId is null) return Results.NotFound(new { error = $"No project with RERA number {reraId}." });
            if (file.Length == 0) return Results.BadRequest(new { error = "The file is empty." });
            if (file.Length > MediaStore.MaxBytes) return Results.BadRequest(new { error = "Photos can be up to 5 MB." });
            try
            {
                await using var stream = file.OpenReadStream();
                var url = await media.SaveAsync(stream, ct);
                await admin.AddPhotoAsync(placeId.Value, url, caption ?? "", addedBy: null, ct);
                return Results.Ok(new { url });
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).DisableAntiforgery();

        api.MapGet("/rera/{reraId}", async (string reraId, ReraLookup lookup, CancellationToken ct) =>
        {
            try
            {
                return await lookup.FindAsync(reraId, ct) is { } listing ? Results.Ok(listing) : Results.NotFound();
            }
            catch (HttpRequestException)
            {
                return Results.Problem("MahaRERA could not be reached. Try again in a minute.", statusCode: 502);
            }
        });
    }
}
