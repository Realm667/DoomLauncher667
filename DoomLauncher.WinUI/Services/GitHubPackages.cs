using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SharpCompress.Compressors.Deflate;

namespace DoomLauncher.WinUI.Services;

internal sealed record RepositoryPackage(string Name, Uri Url, long Size, string? Digest, bool GitBlob, string CacheKey,
    Uri? ArtworkUrl = null);
internal readonly record struct PackageMember(long Size, uint Crc);

internal sealed class GitHubPackages
{
    private const string Repository = "Realm667/DoomLauncher667-Packages";
    private const string Api = "https://api.github.com/repos/" + Repository;
    private static readonly HttpClient Client = new();
    private readonly Dictionary<string, PackageMember[]> _members = [];
    private readonly Dictionary<string, (DateTime Modified, PackageMember Member)> _files = new(StringComparer.OrdinalIgnoreCase);

    static GitHubPackages() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("DoomLauncher667/1.0");

    internal async Task<List<RepositoryPackage>> ListAsync(CancellationToken token)
    {
        var packages = new Dictionary<string, RepositoryPackage>(StringComparer.OrdinalIgnoreCase);
        using var commits = JsonDocument.Parse(await Client.GetByteArrayAsync(Api + "/commits?per_page=1", token));
        var revision = commits.RootElement[0].GetProperty("sha").GetString();
        using var tree = JsonDocument.Parse(await Client.GetByteArrayAsync($"{Api}/git/trees/{revision}?recursive=1", token));
        if (tree.RootElement.GetProperty("truncated").GetBoolean())
            throw new InvalidDataException("Incomplete GitHub file listing.");
        var artwork = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in tree.RootElement.GetProperty("tree").EnumerateArray())
        {
            var path = item.GetProperty("path").GetString()!;
            if (item.GetProperty("type").GetString() != "blob") continue;
            var size = item.GetProperty("size").GetInt64();
            if (!IsPackage(path) && !IsArtwork(path, size)) continue;
            var url = new Uri($"https://raw.githubusercontent.com/{Repository}/{revision}/" +
                string.Join('/', path.Split('/').Select(Uri.EscapeDataString)));
            if (IsArtwork(path, size))
            {
                artwork.TryAdd(Path.ChangeExtension(path, null), url);
                continue;
            }
            var sha = item.GetProperty("sha").GetString()!;
            packages[path] = new(path, url, size, sha, true, sha);
        }
        var releaseVersions = new Dictionary<string, (DateTimeOffset Published, long Id)>(StringComparer.OrdinalIgnoreCase);
        for (var page = 1; ; page++)
        {
            using var releases = JsonDocument.Parse(await Client.GetByteArrayAsync($"{Api}/releases?per_page=100&page={page}", token));
            foreach (var release in releases.RootElement.EnumerateArray())
            {
                if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) continue;
                var version = (release.GetProperty("published_at").GetDateTimeOffset(), release.GetProperty("id").GetInt64());
                var releasePackages = new Dictionary<string, RepositoryPackage>(StringComparer.OrdinalIgnoreCase);
                var releaseArtwork = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
                foreach (var asset in release.GetProperty("assets").EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString()!;
                    var size = asset.GetProperty("size").GetInt64();
                    if (!IsPackage(name) && !IsArtwork(name, size)) continue;
                    var url = new Uri(asset.GetProperty("browser_download_url").GetString()!);
                    if (url.Scheme != "https" || url.Host != "github.com" ||
                        !url.AbsolutePath.StartsWith("/" + Repository + "/releases/download/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsArtwork(name, size))
                    {
                        releaseArtwork.TryAdd(Path.ChangeExtension(name, null), url);
                        continue;
                    }
                    var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
                    var sha = digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? digest[7..] : null;
                    var cacheKey = sha ?? $"asset-{asset.GetProperty("id").GetInt64()}-{asset.GetProperty("updated_at").GetString()}";
                    releasePackages.TryAdd(name, new(name, url, size, sha, false, cacheKey));
                }
                foreach (var (name, package) in releasePackages)
                {
                    if (packages.TryGetValue(name, out var tracked) && tracked.GitBlob ||
                        releaseVersions.TryGetValue(name, out var previous) && previous.CompareTo(version) >= 0) continue;
                    var cover = releaseArtwork.GetValueOrDefault(Path.ChangeExtension(name, null));
                    packages[name] = package with { ArtworkUrl = cover };
                    releaseVersions[name] = version;
                }
            }
            if (releases.RootElement.GetArrayLength() < 100) break;
        }
        return packages.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(package => package.ArtworkUrl is not null ? package :
                package with { ArtworkUrl = artwork.GetValueOrDefault(Path.ChangeExtension(package.Name, null)) })
            .ToList();
    }

    private static bool IsPackage(string path) => path.EndsWith(".dl667pack", StringComparison.OrdinalIgnoreCase);

    private static bool IsArtwork(string path, long size) => size is > 0 and <= 4 * 1024 * 1024
        && Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp";

    // The launcher writes one entries/NNNN/game/file member per mod. The ZIP central
    // directory includes its uncompressed size and CRC, even in older exports.
    internal async Task<PackageMember[]> MembersAsync(RepositoryPackage package, CancellationToken token)
    {
        if (_members.TryGetValue(package.CacheKey, out var cached)) return cached;
        for (long block = 16384; block <= 4194304; block *= 4)
        {
            var count = (int)Math.Min(block, package.Size);
            var start = package.Size - count;
            using var request = new HttpRequestMessage(HttpMethod.Get, package.Url);
            request.Headers.Range = new RangeHeaderValue(start, package.Size - 1);
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode == HttpStatusCode.PartialContent
                ? response.Content.Headers.ContentRange?.From != start || response.Content.Headers.ContentRange?.Length != package.Size
                : start != 0)
                throw new InvalidDataException("Package range unavailable.");
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            var bytes = new byte[count];
            await stream.ReadExactlyAsync(bytes, token);
            if (ReadDirectory(bytes, start) is { } members)
                return _members[package.CacheKey] = members;
            if (start == 0) break;
        }
        throw new InvalidDataException("Invalid package directory.");
    }

    internal static PackageMember[]? ReadDirectory(byte[] bytes, long start)
    {
        var span = bytes.AsSpan();
        for (var end = bytes.Length - 22; end >= 0; end--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(span[end..]) != 0x06054b50 ||
                end + 22 + BinaryPrimitives.ReadUInt16LittleEndian(span[(end + 20)..]) != bytes.Length) continue;
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(span[(end + 16)..]) - start;
            if (offset < 0) return null;
            var members = new List<PackageMember>();
            while (offset + 46 <= end)
            {
                var header = span[(int)offset..end];
                if (BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x02014b50) throw new InvalidDataException();
                var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
                if (46 + nameLength > header.Length) throw new InvalidDataException();
                var parts = Encoding.UTF8.GetString(header.Slice(46, nameLength)).Split('/');
                if (parts.Length == 4 && parts[0] == "entries" && parts[2] == "game" && parts[3].Length > 0)
                    members.Add(new(BinaryPrimitives.ReadUInt32LittleEndian(header[24..]), BinaryPrimitives.ReadUInt32LittleEndian(header[16..])));
                else if (PackageArchiveReference.TryMember(parts, out var reference))
                    members.Add(reference);
                offset += 46 + nameLength + BinaryPrimitives.ReadUInt16LittleEndian(header[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
            }
            if (offset != end || members.Count == 0) throw new InvalidDataException();
            return members.Distinct().ToArray();
        }
        return null;
    }

    internal HashSet<PackageMember> Installed(IEnumerable<string> paths, HashSet<long> sizes, CancellationToken token)
    {
        var result = new HashSet<PackageMember>();
        var buffer = new byte[131072];
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            if (!info.Exists || !sizes.Contains(info.Length)) continue;
            if (!_files.TryGetValue(path, out var cached) || cached.Member.Size != info.Length || cached.Modified != info.LastWriteTimeUtc)
            {
                var crc = new CRC32();
                using var input = File.OpenRead(path);
                int read;
                while ((read = input.Read(buffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    crc.SlurpBlock(buffer, 0, read);
                }
                cached = (info.LastWriteTimeUtc, new PackageMember(info.Length, unchecked((uint)crc.Crc32Result)));
                _files[path] = cached;
            }
            result.Add(cached.Member);
        }
        return result;
    }

    internal static async Task<string> DownloadAsync(RepositoryPackage package, string destination, IProgress<double> progress, CancellationToken token)
    {
        using var response = await Client.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(package.GitBlob ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256);
        if (package.GitBlob) hash.AppendData(Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {package.Size}\0")));
        var buffer = new byte[131072];
        int read;
        var lastPercent = -1;
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        {
            if (output.Position + read > package.Size) throw new InvalidDataException("Package size mismatch.");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            var percent = (int)(output.Position * 100d / package.Size);
            if (percent != lastPercent)
            {
                progress.Report(percent);
                lastPercent = percent;
            }
        }
        if (output.Position != package.Size || package.Digest is not null &&
            !Convert.ToHexString(hash.GetHashAndReset()).Equals(package.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Package checksum mismatch.");
        return destination;
    }
}
