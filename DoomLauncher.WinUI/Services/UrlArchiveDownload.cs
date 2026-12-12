using System.IO.Compression;
using System.Net;
using System.Net.Http;

namespace DoomLauncher.WinUI.Services;

internal static class UrlArchiveDownload
{
    internal static readonly Uri AlternateMirror = new("https://ftp.fu-berlin.de/pc/games/idgames/");

    internal static string FailureKey(Exception error, bool importing = false)
    {
        if (!importing)
        {
            if (error is HttpRequestException { InnerException: { } inner }) error = inner;
            if (error is HttpRequestException { StatusCode: not null } or InvalidDataException or EndOfStreamException)
                return "UxMirror";
            if (error is HttpRequestException or HttpIOException or OperationCanceledException or TimeoutException
                or System.Net.Sockets.SocketException) return "UxNetwork";
        }
        return error is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException
            ? "UxLocal" : "UxImportError";
    }

    internal const string DefaultIdGamesMirror = "https://youfailit.net/pub/idgames/";
    internal static bool IsHttpUrl(Uri? uri) => uri is { IsAbsoluteUri: true, Host.Length: > 0 }
        && uri.Scheme is "https" or "http";

    internal static async Task<string?> DownloadAsync(HttpClient client, Uri uri, string directory,
        IProgress<double>? progress, CancellationToken token, Uri? idGamesMirror = null)
    {
        if (!IsHttpUrl(uri)) throw new ArgumentException("An HTTP or HTTPS URL is required.", nameof(uri));
        return TryGetIdGamesPath(uri) is { } relativePath
            ? await DownloadIdGamesAsync(client, relativePath, directory, progress, token, idGamesMirror)
            : await DownloadDirectAsync(client, uri, directory, progress, token);
    }

    internal static async Task<string?> DownloadIdGamesAsync(HttpClient client, string relativePath, string directory,
        IProgress<double>? progress, CancellationToken token, Uri? preferredMirror, string? destinationPath = null)
    {
        var mirrors = new[] { preferredMirror, new Uri(DefaultIdGamesMirror), AlternateMirror };
        var verifyZip = relativePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        Exception? failure = null;
        foreach (var mirror in mirrors.OfType<Uri>().Where(IsHttpUrl).Distinct())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var path = await DownloadDirectAsync(client, new Uri(mirror, relativePath), directory, progress, token,
                    verifyZip, destinationPath);
                if (path is not null) return path;
            }
            catch (Exception error) when (error is HttpRequestException or HttpIOException or EndOfStreamException or InvalidDataException
                || error is OperationCanceledException && !token.IsCancellationRequested)
            {
                failure = error;
            }
        }

        token.ThrowIfCancellationRequested();
        if (failure is not null)
            throw new HttpRequestException("The /idgames mirrors did not provide the requested archive.", failure);
        return null;
    }

    internal static string? TryGetIdGamesPath(Uri uri)
    {
        if (!IsHttpUrl(uri) || !IsDoomworld(uri)) return null;
        var segments = uri.AbsolutePath.Trim('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
        if (segments.Length < 3 || !segments[0].Equals("idgames", StringComparison.OrdinalIgnoreCase)
            || segments[1].Equals("api", StringComparison.OrdinalIgnoreCase) || uri.AbsolutePath.EndsWith('/')
            || segments.Skip(1).Any(part => part.Length == 0 || part is "." or ".."
                || part.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '.'))))
            return null;
        if (!segments[^1].EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) segments[^1] += ".zip";
        return string.Join('/', segments.Skip(1));
    }

    private static bool IsDoomworld(Uri uri) => uri.Host is "doomworld.com" or "www.doomworld.com" or "legacy.doomworld.com";

    private static string? AttachmentId(Uri uri) => IsDoomworld(uri)
        && uri.AbsolutePath.Equals("/applications/core/interface/file/attachment.php", StringComparison.OrdinalIgnoreCase)
        ? uri.Query.TrimStart('?').Split('&').Where(item => item.StartsWith("id=", StringComparison.OrdinalIgnoreCase))
            .Select(item => item[3..]).FirstOrDefault(id => id.Length is > 0 and <= 16 && id.All(char.IsAsciiDigit)) : null;

    private static async Task<string?> DownloadDirectAsync(HttpClient client, Uri uri, string directory,
        IProgress<double>? progress, CancellationToken token, bool verifyZip = false, string? destinationPath = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (destinationPath is not null)
            request.Headers.Accept.ParseAdd("application/zip, application/octet-stream, */*");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var id = AttachmentId(uri);
        var markup = string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase);
        if (id is not null && (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized || markup))
            throw new BrowserArchiveDownloadRequiredException(uri);
        response.EnsureSuccessStatusCode();
        var disposition = response.Content.Headers.ContentDisposition;
        var finalUri = response.RequestMessage?.RequestUri ?? uri;
        var names = new[] { disposition?.FileNameStar, disposition?.FileName,
            Uri.UnescapeDataString(finalUri.AbsolutePath), Uri.UnescapeDataString(uri.AbsolutePath) };
        var fileName = destinationPath is not null ? Path.GetFileName(destinationPath) : names.OfType<string>().Select(name => Path.GetFileName(name.Trim('"')))
            .FirstOrDefault(name => name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && ModImportBatch.SupportedExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase));
        if (markup || fileName is null && id is null)
            return null;

        await using var source = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[65536];
        var prefixLength = await source.ReadAtLeastAsync(buffer.AsMemory(0, 8), 8, false, token);
        if (fileName is null)
        {
            var extension = SniffAttachmentExtension(buffer.AsSpan(0, prefixLength));
            if (extension is null) return null;
            fileName = $"doomworld-attachment-{id}{extension}";
        }
        if (prefixLength == 0) return null;
        if (destinationPath is null)
            Directory.CreateDirectory(directory);
        var path = destinationPath ?? Path.Combine(directory, fileName);
        var partial = path + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            await using (var destination = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
                await CopyArchiveAsync(response, source, destination, buffer, prefixLength, progress, token);
            if (verifyZip)
            {
                using var archive = ZipFile.OpenRead(partial);
                _ = archive.Entries.Count;
            }
            token.ThrowIfCancellationRequested();
            File.Move(partial, path, overwrite: destinationPath is not null);
        }
        finally { File.Delete(partial); }
        progress?.Report(100);
        return path;
    }

    private static string? SniffAttachmentExtension(ReadOnlySpan<byte> prefix)
    {
        if (prefix.StartsWith("IWAD"u8) || prefix.StartsWith("PWAD"u8)) return ".wad";
        if (prefix.StartsWith<byte>([0x50, 0x4b, 0x03, 0x04]) || prefix.StartsWith<byte>([0x50, 0x4b, 0x05, 0x06])) return ".zip";
        if (prefix.StartsWith<byte>([0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c])) return ".7z";
        if (prefix.StartsWith("Rar!\x1a\a"u8)) return ".rar";
        return null;
    }

    private static async Task CopyArchiveAsync(HttpResponseMessage response, Stream source, Stream destination, byte[] buffer,
        int prefixLength, IProgress<double>? progress, CancellationToken token)
    {
        await destination.WriteAsync(buffer.AsMemory(0, prefixLength), token);
        var expectedSize = response.Content.Headers.ContentLength;
        long downloaded = prefixLength;
        var reportedProgress = -1;
        int read;
        while ((read = await source.ReadAsync(buffer, token)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), token);
            downloaded += read;
            if (expectedSize is not > 0) continue;
            var value = (int)Math.Min(99, downloaded * 100d / expectedSize.Value);
            if (value == reportedProgress) continue;
            reportedProgress = value;
            progress?.Report(value);
        }
        if (expectedSize.HasValue && downloaded != expectedSize.Value)
            throw new EndOfStreamException("The archive download was incomplete.");
    }
}

internal sealed class BrowserArchiveDownloadRequiredException(Uri uri) : InvalidOperationException
{
    internal Uri Url { get; } = uri;
}
