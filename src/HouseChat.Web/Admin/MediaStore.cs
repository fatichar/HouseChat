using System.Buffers.Binary;
using System.Text.RegularExpressions;
using HouseChat.Data;
using HouseChat.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HouseChat.Web.Admin;

public sealed class StorageOptions
{
    /// <summary>Where uploaded photos live. Empty: App_Data/media under the app (development). On the VPS: a Docker volume.</summary>
    public string MediaRoot { get; set; } = "";
}

/// <summary>
/// Stores uploaded photos on disk and serves them at /media/{file} (private ones at /private-media/{file}, to claimants only). JPEG and PNG only, up to 5 MB.
/// Metadata (EXIF, XMP, text chunks) is removed before saving: phone photos carry GPS coordinates,
/// which on a housing site can reveal where someone lives. Object storage (R2/B2) can replace this later.
/// </summary>
public sealed partial class MediaStore
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public string Root { get; }

    public MediaStore(IOptions<StorageOptions> options, IWebHostEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(env);
        Root = string.IsNullOrWhiteSpace(options.Value.MediaRoot)
            ? Path.Combine(env.ContentRootPath, "App_Data", "media")
            : options.Value.MediaRoot;
        Directory.CreateDirectory(Root);
    }

    /// <summary>A store rooted at a folder (tests, tools).</summary>
    public MediaStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = root;
        Directory.CreateDirectory(Root);
    }

    private string PrivateRoot => Path.Combine(Root, "private");

    /// <summary>Url prefix of private photos, served only by the authorised endpoint (never the public /media path).</summary>
    public const string PrivatePrefix = "/private-media/";

    /// <summary>Saves a photo and returns its public URL ("/media/….jpg"). Throws InvalidDataException for anything else.</summary>
    public async Task<string> SaveAsync(Stream input, CancellationToken ct = default)
    {
        var (name, clean) = await CleanAsync(input, ct);
        await File.WriteAllBytesAsync(Path.Combine(Root, name), clean, ct);
        return $"/media/{name}";
    }

    /// <summary>
    /// Saves a photo that only authorised members may fetch and returns its URL ("/private-media/….jpg"). It lives in a
    /// subfolder the public /media path can't reach; /private-media checks who is asking.
    /// </summary>
    public async Task<string> SavePrivateAsync(Stream input, CancellationToken ct = default)
    {
        var (name, clean) = await CleanAsync(input, ct);
        Directory.CreateDirectory(PrivateRoot);
        await File.WriteAllBytesAsync(Path.Combine(PrivateRoot, name), clean, ct);
        return $"{PrivatePrefix}{name}";
    }

    /// <summary>The file for a /private-media name, or null if it isn't one we issue.</summary>
    public string? PrivatePathFor(string name) =>
        FileName().IsMatch(name) && File.Exists(Path.Combine(PrivateRoot, name)) ? Path.Combine(PrivateRoot, name) : null;

    /// <summary>Removes a stored photo by the URL SaveAsync or SavePrivateAsync returned. Missing files are ignored.</summary>
    public void Delete(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var name = url[(url.LastIndexOf('/') + 1)..];
        if (!FileName().IsMatch(name)) return;
        var path = url.StartsWith(PrivatePrefix, StringComparison.Ordinal) ? Path.Combine(PrivateRoot, name) : Path.Combine(Root, name);
        if (File.Exists(path)) File.Delete(path);
    }

    private static async Task<(string Name, byte[] Clean)> CleanAsync(Stream input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, ct);
        if (buffer.Length > MaxBytes) throw new InvalidDataException("Photos can be up to 5 MB.");
        var bytes = buffer.ToArray();

        var (ext, clean) = bytes switch
        {
            [0xFF, 0xD8, ..] => ("jpg", StripJpeg(bytes)),
            [0x89, 0x50, 0x4E, 0x47, ..] => ("png", StripPng(bytes)),
            _ => throw new InvalidDataException("Use a JPEG or PNG photo."),
        };
        return ($"{Guid.NewGuid():N}.{ext}", clean);
    }

    /// <summary>The file for a /media name, or null if the name isn't one we issue (no paths, no traversal).</summary>
    public string? PathFor(string name) =>
        FileName().IsMatch(name) && File.Exists(Path.Combine(Root, name)) ? Path.Combine(Root, name) : null;

    [GeneratedRegex("^[0-9a-f]{32}\\.(jpg|png)$")]
    private static partial Regex FileName();

    /// <summary>Drops APP1 (EXIF/XMP), APP13 (IPTC) and COM segments from a JPEG; image data is copied unchanged.</summary>
    public static byte[] StripJpeg(byte[] src)
    {
        using var output = new MemoryStream(src.Length);
        output.Write(src, 0, 2); // SOI
        var i = 2;
        while (i + 4 <= src.Length && src[i] == 0xFF)
        {
            var marker = src[i + 1];
            if (marker == 0xDA) break; // start of scan: the rest is image data
            var length = BinaryPrimitives.ReadUInt16BigEndian(src.AsSpan(i + 2));
            var end = i + 2 + length;
            if (end > src.Length) throw new InvalidDataException("That JPEG looks damaged.");
            var drop = marker is 0xE1 or 0xED or 0xFE;
            if (!drop) output.Write(src, i, end - i);
            i = end;
        }
        output.Write(src, i, src.Length - i);
        return output.ToArray();
    }

    /// <summary>Drops eXIf and text chunks (tEXt, zTXt, iTXt) from a PNG.</summary>
    public static byte[] StripPng(byte[] src)
    {
        using var output = new MemoryStream(src.Length);
        output.Write(src, 0, 8); // signature
        var i = 8;
        while (i + 12 <= src.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(src.AsSpan(i));
            var type = System.Text.Encoding.ASCII.GetString(src, i + 4, 4);
            var end = i + 12 + length;
            if (length < 0 || end > src.Length) throw new InvalidDataException("That PNG looks damaged.");
            if (type is not ("eXIf" or "tEXt" or "zTXt" or "iTXt")) output.Write(src, i, end - i);
            i = end;
            if (type == "IEND") break;
        }
        return output.ToArray();
    }
}

public static class MediaEndpoints
{
    public static void MapMedia(this WebApplication app)
    {
        app.MapGet("/media/{name}", (string name, MediaStore store, HttpContext http) =>
        {
            var path = store.PathFor(name);
            if (path is null) return Results.NotFound();
            // Names are random and never reused, so the file can be cached for a long time.
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.File(path, ContentType(name));
        });

        // Private home photos: only a claimant of the flat's page may fetch one. Everyone else, signed in or not,
        // gets the same 404 as for a file that doesn't exist.
        app.MapGet("/private-media/{name}", async (string name, MediaStore store, HouseChatDb db, HttpContext http, CancellationToken ct) =>
        {
            var userId = ClaimsCurrentUser.FromPrincipal(http.User);
            var path = store.PrivatePathFor(name);
            if (userId is null || path is null) return Results.NotFound();
            var url = MediaStore.PrivatePrefix + name;
            if (!await MayViewPrivatePhotoAsync(db, userId.Value, url, ct)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.File(path, ContentType(name));
        });
    }

    /// <summary>True when the user holds an accepted claim on the flat the private photo belongs to. Pending and declined claims don't.</summary>
    public static Task<bool> MayViewPrivatePhotoAsync(HouseChatDb db, long userId, string url, CancellationToken ct) =>
        db.HomePhotos.AnyAsync(p => p.Url == url
            && db.ProjectUnits.Any(u => u.HomePlaceId == p.PlaceId
                && db.UnitClaims.Any(c => c.UnitId == u.Id && c.UserId == userId && c.Status == HouseChat.Domain.ClaimStatus.Accepted)), ct);

    private static string ContentType(string name) => name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg";
}
