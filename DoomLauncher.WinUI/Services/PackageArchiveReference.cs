using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using SharpCompress.Compressors.Deflate;

namespace DoomLauncher.WinUI.Services;

internal sealed record PackageArchiveReference(int Id, string ArchivePath, string Sha256, long Size, uint Crc32)
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly Uri Berlin = new("https://ftp.fu-berlin.de/pc/games/idgames/");
    static PackageArchiveReference() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("DoomLauncher667/1.0");

    internal static bool ValidPath(string? path) => path is { Length: > 0 and <= 1024 }
        && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
        && path.Split('/').All(p => p.Length > 0 && p is not "." and not ".." &&
            p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'));

    internal string MemberName(string key, string fileName) =>
        $"{key}/idgames/{Size.ToString(CultureInfo.InvariantCulture)}-{Crc32:x8}/{fileName}";

    internal static bool TryMember(string[] parts, out PackageMember member)
    {
        member = default;
        if (parts.Length != 5 || parts[0] != "entries" || parts[2] != "idgames" ||
            !parts[4].EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || parts[4].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;
        var key = parts[3].Split('-');
        if (key.Length != 2 || !long.TryParse(key[0], NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            || size is <= 0 or > uint.MaxValue || key[1].Length != 8
            || !uint.TryParse(key[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var crc)) return false;
        member = new(size, crc);
        return true;
    }

    internal static async Task<PackageArchiveReference> ReadAsync(ZipArchive zip, string name, int? id, CancellationToken token)
    {
        if (!TryMember(name.Split('/'), out var member) || zip.GetEntry(name) is not { Length: > 0 and <= 8192 } entry)
            throw new InvalidDataException($"Invalid /idgames package entry: {name}");
        await using var stream = entry.Open();
        var reference = await JsonSerializer.DeserializeAsync<PackageArchiveReference>(stream, cancellationToken: token);
        if (reference is null || reference.Id <= 0 || id.HasValue && id != reference.Id ||
            !ValidPath(reference.ArchivePath) || reference.Sha256 is not { Length: 64 } ||
            !reference.Sha256.All(char.IsAsciiHexDigit) || member != new PackageMember(reference.Size, reference.Crc32))
            throw new InvalidDataException($"Invalid /idgames reference: {name}");
        return reference;
    }

    internal async Task<bool> MatchesAsync(string? file, CancellationToken token)
    {
        if (file is null || !File.Exists(file) || new FileInfo(file).Length != Size) return false;
        await using var stream = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(Sha256, StringComparison.OrdinalIgnoreCase);
    }

    internal async Task FetchAsync(Uri preferred, string? destination, CancellationToken token, HttpClient? client = null)
    {
        Exception? last = null;
        foreach (var mirror in new[] { preferred, Berlin, new Uri(UrlArchiveDownload.DefaultIdGamesMirror) }.Distinct())
        {
            try
            {
                using var response = await (client ?? Client).GetAsync(new Uri(mirror, ArchivePath), HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long length && length != Size) throw new InvalidDataException("Archive size changed.");
                await using var source = await response.Content.ReadAsStreamAsync(token);
                await using var output = destination is null ? Stream.Null : File.Create(destination);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var crc = new CRC32();
                long total = 0;
                var bytes = new byte[131072];
                int read;
                while ((read = await source.ReadAsync(bytes, token)) > 0)
                {
                    if ((total += read) > Size) throw new InvalidDataException("Archive exceeds the expected size.");
                    hash.AppendData(bytes, 0, read);
                    crc.SlurpBlock(bytes, 0, read);
                    await output.WriteAsync(bytes.AsMemory(0, read), token);
                }
                if (total != Size || unchecked((uint)crc.Crc32Result) != Crc32 ||
                    !Convert.ToHexString(hash.GetHashAndReset()).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Archive checksum changed.");
                return;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException ||
                e is OperationCanceledException && !token.IsCancellationRequested)
            { last = e; }
        }
        throw new IOException($"No mirror supplied the verified /idgames archive '{ArchivePath}'.", last);
    }

    internal static async Task<PackageArchiveReference?> ForExportAsync(IdGamesService service, Uri mirror, int id,
        string? directory, string file, CancellationToken token)
    {
        if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return null;
        var path = directory?.Trim('/') + "/" + Path.GetFileName(file).ToLowerInvariant();
        try
        {
            var item = await service.GetByIdAsync(id, token);
            if (item is not null) path = item.Directory.Trim('/') + "/" + item.FileName;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException ||
            ex is OperationCanceledException && !token.IsCancellationRequested) { }
        if (!ValidPath(path)) return null;
        await using var stream = File.OpenRead(file);
        var crc = new CRC32();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[131072];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            crc.SlurpBlock(buffer,0,read);
            hash.AppendData(buffer,0,read);
        }
        var reference = new PackageArchiveReference(id,path,Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(),stream.Length,unchecked((uint)crc.Crc32Result));
        try { await reference.FetchAsync(mirror, null, token); return reference; }
        catch (IOException) { return null; }
    }
}
