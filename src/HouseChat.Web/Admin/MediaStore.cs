using System.Buffers.Binary;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace HouseChat.Web.Admin;

public sealed class StorageOptions
{
    /// <summary>Where uploaded photos live. Empty: App_Data/media under the app (development). On the VPS: a Docker volume.</summary>
    public string MediaRoot { get; set; } = "";
}

/// <summary>
/// Stores uploaded photos on disk and serves them at /media/{file}. JPEG and PNG only, up to 5 MB.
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

    /// <summary>Saves a photo and returns its public URL ("/media/….jpg"). Throws InvalidDataException for anything else.</summary>
    public async Task<string> SaveAsync(Stream input, CancellationToken ct = default)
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
        var name = $"{Guid.NewGuid():N}.{ext}";
        await File.WriteAllBytesAsync(Path.Combine(Root, name), clean, ct);
        return $"/media/{name}";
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
    public static void MapMedia(this WebApplication app) =>
        app.MapGet("/media/{name}", (string name, MediaStore store, HttpContext http) =>
        {
            var path = store.PathFor(name);
            if (path is null) return Results.NotFound();
            // Names are random and never reused, so the file can be cached for a long time.
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.File(path, name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg");
        });
}
