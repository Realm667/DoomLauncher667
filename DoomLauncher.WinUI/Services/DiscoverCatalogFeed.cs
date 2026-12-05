using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DoomLauncher.WinUI.Services;

internal static class DiscoverCatalogFeed
{
    private const int FileLimit = 1024 * 1024;
    private const int CatalogLimit = 16 * FileLimit;
    private const string DirectoryUrl = "https://api.github.com/repos/Realm667/DoomLauncher667/contents/Collections?ref=main";
    private const string RawUrl = "https://raw.githubusercontent.com/Realm667/DoomLauncher667/main/Collections/";
    private static readonly HttpClient Client = LauncherUpdateService.CreateClient();

    private static bool ValidId(string id) => id.Length is > 0 and <= 80 &&
        id[0] is >= 'a' and <= 'z' && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    internal static IReadOnlyList<DiscoverCollection> Parse(IReadOnlyDictionary<string, byte[]> files)
    {
        if (files.Count is 0 or > 1000 || files.Values.Sum(bytes => (long)bytes.Length) > CatalogLimit)
            throw new InvalidDataException("Invalid collection catalog size.");
        var result = new List<DiscoverCollection>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var identities = new Dictionary<int, PackageArchiveReference>();
        foreach (var (file, bytes) in files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (bytes.Length > FileLimit) throw new InvalidDataException("Collection is too large.");
            var collection = JsonSerializer.Deserialize<DiscoverCollection>(bytes);
            if (collection?.Id is not { } id || !ValidId(id) || file != id + ".json" ||
                collection.Cover is { } cover && !ValidCover(id, cover) ||
                string.IsNullOrWhiteSpace(collection.Name) || collection.Name.Length > 120 || collection.Name.Any(char.IsControl) ||
                !names.Add(collection.Name) || collection.Entries is not { Length: > 0 and <= 4096 })
                throw new InvalidDataException($"Invalid collection: {file}");
            var filenames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<int>();
            foreach (var entry in collection.Entries)
            {
                if (entry?.Reference is not { } reference || string.IsNullOrWhiteSpace(entry.Title) || entry.Author is null ||
                    reference.Id <= 0 || !ids.Add(reference.Id) || !PackageArchiveReference.ValidPath(reference.ArchivePath) ||
                    reference.Size is <= 0 or > uint.MaxValue || reference.Sha256 is not { Length: 64 } ||
                    !reference.Sha256.All(char.IsAsciiHexDigit) || !filenames.Add(Path.GetFileName(reference.ArchivePath)) ||
                    identities.TryGetValue(reference.Id, out var previous) && previous != reference)
                    throw new InvalidDataException($"Invalid /idgames entry in {file}.");
                identities[reference.Id] = reference;
            }
            result.Add(collection);
        }
        return result;
    }

    internal static async Task<IReadOnlyDictionary<string, byte[]>> LoadCacheAsync(string path, CancellationToken token)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length <= CatalogLimit * 2)
            {
                await using var stream = File.OpenRead(path);
                var files = await JsonSerializer.DeserializeAsync<Dictionary<string, byte[]>>(stream, cancellationToken: token);
                if (files is not null)
                {
                    Parse(files);
                    return files;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { System.Diagnostics.Trace.TraceWarning("Collection cache: {0}", ex.Message); }
        return DiscoverCatalog.BuiltInFiles;
    }

    internal static string BlobId(byte[] bytes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {bytes.Length}\0")));
        hash.AppendData(bytes);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static bool ValidCover(string id, DiscoverCover cover) =>
        (cover.Path == $"covers/{id}.jpg" || cover.Path == $"covers/{id}.png") &&
        cover.Sha256 is { Length: 64 } && cover.Sha256.All(char.IsAsciiHexDigit);

    internal static async Task<byte[]?> ReadCoverAsync(DiscoverCollection collection, string cacheDirectory,
        CancellationToken token, HttpClient? client = null)
    {
        if (collection.Cover is not { } cover) return null;
        if (!ValidId(collection.Id) || !ValidCover(collection.Id, cover)) throw new InvalidDataException("Invalid collection cover.");
        const int limit = 8 * 1024 * 1024;
        bool Matches(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).Equals(cover.Sha256, StringComparison.OrdinalIgnoreCase);
        var name = Path.GetFileName(cover.Path);
        using var embedded = typeof(DiscoverCatalog).Assembly.GetManifestResourceStream("DoomLauncher667.DiscoverCovers." + name);
        if (embedded is not null)
        {
            using var buffer = new MemoryStream();
            await embedded.CopyToAsync(buffer, token);
            var original = buffer.ToArray();
            if (Matches(original)) return original;
        }
        var path = Path.Combine(cacheDirectory, cover.Sha256.ToLowerInvariant() + Path.GetExtension(name));
        if (File.Exists(path) && new FileInfo(path).Length <= limit)
        {
            var cached = await File.ReadAllBytesAsync(path, token);
            if (Matches(cached)) return cached;
        }
        var bytes = await ReadAsync(client ?? Client, RawUrl + cover.Path, token, limit);
        if (!Matches(bytes)) throw new InvalidDataException($"Collection cover checksum mismatch: {name}");
        Directory.CreateDirectory(cacheDirectory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token);
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
        return bytes;
    }

    private static async Task<byte[]> ReadAsync(HttpClient client, string url, CancellationToken token, int limit = FileLimit)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(limit, token);
        return await response.Content.ReadAsByteArrayAsync(token);
    }

    internal static async Task<IReadOnlyDictionary<string, byte[]>> RefreshAsync(IReadOnlyDictionary<string, byte[]> current,
        string cachePath, CancellationToken token, HttpClient? client = null)
    {
        client ??= Client;
        using var listing = JsonDocument.Parse(await ReadAsync(client, DirectoryUrl, token));
        // GitHub truncates the Contents endpoint at 1000 directory entries.
        if (listing.RootElement.GetArrayLength() >= 1000) throw new InvalidDataException("Incomplete collection directory.");
        var updated = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        var changed = false;
        foreach (var item in listing.RootElement.EnumerateArray())
        {
            if (item.GetProperty("type").GetString() != "file" || item.GetProperty("name").GetString() is not { } name ||
                !name.EndsWith(".json", StringComparison.Ordinal)) continue;
            var sha = item.GetProperty("sha").GetString();
            if (!ValidId(name[..^5]) || sha is not { Length: 40 } || !sha.All(char.IsAsciiHexDigit))
                throw new InvalidDataException("Invalid collection directory.");
            if (!current.TryGetValue(name, out var bytes) || BlobId(bytes) != sha)
            {
                bytes = await ReadAsync(client, RawUrl + name, token);
                if (BlobId(bytes) != sha) throw new InvalidDataException("Collection changed during refresh.");
                changed = true;
            }
            if ((total += bytes.Length) > CatalogLimit) throw new InvalidDataException("Collection catalog is too large.");
            updated.Add(name, bytes);
        }
        if (!changed && updated.Count == current.Count) return current;
        Parse(updated);
        Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
        var temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temporary))
                await JsonSerializer.SerializeAsync(stream, updated, cancellationToken: token);
            File.Move(temporary, cachePath, true);
        }
        finally { File.Delete(temporary); }
        return updated;
    }
}
