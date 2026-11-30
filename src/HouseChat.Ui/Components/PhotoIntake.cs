using HouseChat.Ui.Services;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace HouseChat.Ui.Components;

/// <summary>A photo picked in the browser and held until the message is sent: its bytes and a small preview.</summary>
public sealed class PendingPhoto(byte[] bytes, string thumb, string name)
{
    public Guid Key { get; } = Guid.NewGuid();
    public byte[] Bytes { get; } = bytes;
    /// <summary>A data: URL of a small JPEG preview made by the browser.</summary>
    public string Thumb { get; } = thumb;
    public string Name { get; } = name;

    public PhotoUpload ToUpload() => new(new MemoryStream(Bytes, writable: false));
}

/// <summary>
/// The browser-side checks for member photos (JPEG or PNG, 5 MB each, a set number per message). The server checks again
/// and strips location data; these only save a wasted upload and say what's wrong straight away.
/// </summary>
public static class PhotoIntake
{
    public const long MaxBytes = 5 * 1024 * 1024;
    private static readonly string[] Types = ["image/jpeg", "image/png"];

    /// <summary>
    /// Every file the picker handed over. <c>GetMultipleFiles(n)</c> throws when more than n were picked, which in an
    /// event handler would end the whole interactive session; <see cref="ReadAsync"/> keeps only as many as there is room for.
    /// </summary>
    public static IReadOnlyList<IBrowserFile> Picked(InputFileChangeEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.FileCount == 0 ? [] : e.GetMultipleFiles(e.FileCount);
    }

    /// <summary>Reads the picked files, keeping at most <paramref name="room"/>. Returns them and a short error for any left out.</summary>
    public static async Task<(List<PendingPhoto> Photos, string? Error)> ReadAsync(IReadOnlyList<IBrowserFile> files, int room, int max)
    {
        ArgumentNullException.ThrowIfNull(files);
        var photos = new List<PendingPhoto>();
        string? error = null;
        foreach (var file in files)
        {
            if (photos.Count >= room)
            {
                error = $"Up to {max} photos at a time.";
                break;
            }
            if (!Types.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
            {
                error = "Photos must be JPEG or PNG.";
                continue;
            }
            if (file.Size > MaxBytes)
            {
                error = "Each photo can be up to 5 MB.";
                continue;
            }
            try
            {
                using var buffer = new MemoryStream((int)file.Size);
                await using (var stream = file.OpenReadStream(MaxBytes))
                    await stream.CopyToAsync(buffer);
                var thumb = await ThumbAsync(file);
                photos.Add(new PendingPhoto(buffer.ToArray(), thumb, file.Name));
            }
            catch (Exception ex) when (ex is IOException or JSException or OperationCanceledException or InvalidOperationException)
            {
                error = "A photo couldn't be read. Try again.";
            }
        }
        return (photos, error);
    }

    private static async Task<string> ThumbAsync(IBrowserFile file)
    {
        try
        {
            // The browser never answers for a file it can't decode (its image onerror doesn't reject), so don't wait for the
            // interop timeout: that would surface as an unhandled exception a minute later and end the session.
            var small = await file.RequestImageFileAsync("image/jpeg", 160, 160).AsTask().WaitAsync(ThumbTimeout);
            using var buffer = new MemoryStream();
            await using (var stream = small.OpenReadStream(MaxBytes))
                await stream.CopyToAsync(buffer);
            return "data:image/jpeg;base64," + Convert.ToBase64String(buffer.ToArray());
        }
        catch (InvalidOperationException)
        {
            return "";
        }
        catch (IOException)
        {
            return "";
        }
        catch (JSException)
        {
            return "";
        }
        catch (TimeoutException)
        {
            return "";
        }
        catch (OperationCanceledException)
        {
            return "";
        }
    }

    private static readonly TimeSpan ThumbTimeout = TimeSpan.FromSeconds(10);
}
