using System.Text;
using HouseChat.Ui.Services;

namespace HouseChat.Web.Services;

/// <summary>
/// HTTP endpoints for petitions. Only the export needs one (a file download can't come from a Blazor call):
///   GET /petitions/{id}/export.csv   the signature list, for the petition's organiser only; 404 for everyone else, signed in or not.
/// </summary>
public static class PetitionEndpoints
{
    public static void MapPetitionEndpoints(this WebApplication app)
    {
        app.MapGet("/petitions/{id:long}/export.csv", async (long id, IPetitionService petitions, HttpContext http, CancellationToken ct) =>
        {
            var export = await petitions.ExportCsvAsync(id, ct);
            if (export is null) return Results.NotFound();
            // A list of names: never cached or shared by a proxy.
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            // A byte order mark so Excel reads the names as UTF-8.
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(export.Csv)).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", export.FileName);
        });
    }
}
