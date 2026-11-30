using System.Net.Http;

namespace DoomLauncher.WinUI.Services;

internal static class UrlArchiveDownload
{
    internal static bool IsHttpUrl(Uri? uri) => uri is { IsAbsoluteUri: true, Host.Length: > 0 }
        && uri.Scheme is "https" or "http";

    internal static async Task<string?> DownloadAsync(HttpClient client, Uri uri, string directory,
        IProgress<double>? progress, CancellationToken token)
    {
        if (!IsHttpUrl(uri)) throw new ArgumentException("An HTTP or HTTPS URL is required.", nameof(uri));
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        var disposition = response.Content.Headers.ContentDisposition;
        var finalUri = response.RequestMessage?.RequestUri ?? uri;
        var names = new[] { disposition?.FileNameStar, disposition?.FileName,
            Uri.UnescapeDataString(finalUri.AbsolutePath), Uri.UnescapeDataString(uri.AbsolutePath) };
        var fileName = names.OfType<string>().Select(name => Path.GetFileName(name.Trim('"')))
            .FirstOrDefault(name => name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && ModImportBatch.SupportedExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase));
        if (fileName is null || response.Content.Headers.ContentType?.MediaType == "text/html")
            return null;

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
        var buffer = new byte[65536];
        var expectedSize = response.Content.Headers.ContentLength;
        long downloaded = 0;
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
        progress?.Report(100);
        return path;
    }
}
