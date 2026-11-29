using HouseChat.Data.Seeding;
using HouseChat.Ui;

namespace HouseChat.Web.Admin;

/// <summary>
/// JSON API for moderators, for bulk work and scripts. Same sign-in cookie and Moderator policy as the console.
///   POST /api/admin/import          seed-format JSON (localities, projects, phases, facts); existing rows are left alone
///   GET  /api/admin/rera/{reraId}   what MahaRERA's public list says about a RERA number
/// </summary>
public static class AdminApi
{
    public static void MapAdminApi(this WebApplication app)
    {
        var api = app.MapGroup("/api/admin").RequireAuthorization(HcClaims.ModeratorPolicy);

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
