using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpCompress.Archives;
using SharpCompress.Readers;

namespace DoomLauncher.WinUI.Services;

// Hashes identify a release. UZDoom's ordered lump rules identify an edition,
// but never establish a file version or promise engine compatibility.
internal static class IwadVersionDetector
{
    private const long MaximumSize = 512L * 1024 * 1024;
    private const string LabelPrefix = "IWAD-ID:";
    private static readonly SemaphoreSlim CatalogLock = new(1, 1);
    private static IReadOnlyList<IwadHashEntry>? _catalog;
    private static IdentityCatalog? _identities;
    private static Dictionary<(string Md5, long Size), IwadVersionNote> _versionNotes = [];
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal static async Task EnsureLoadedAsync(CancellationToken token = default)
    {
        if (_catalog is not null) return;
        await CatalogLock.WaitAsync(token);
        try
        {
            if (_catalog is not null) return;
            var directory = Path.Combine(AppContext.BaseDirectory, "Assets");
            var hashes = JsonSerializer.Deserialize<List<IwadHashEntry>>(
                await File.ReadAllTextAsync(Path.Combine(directory, "iwad-hashes.json"), token), JsonOptions) ?? [];
            _identities = JsonSerializer.Deserialize<IdentityCatalog>(
                await File.ReadAllTextAsync(Path.Combine(directory, "iwad-identities.json"), token), JsonOptions)
                ?? throw new InvalidDataException("Missing IWAD identities.");
            var notesPath = Path.Combine(directory, "iwad-version-notes.json");
            if (File.Exists(notesPath))
            {
                var notes = JsonSerializer.Deserialize<List<IwadVersionNote>>(
                    await File.ReadAllTextAsync(notesPath, token), JsonOptions) ?? [];
                _versionNotes = notes.ToDictionary(note => (note.Md5.ToUpperInvariant(), note.Size));
            }
            _catalog = hashes;
        }
        finally { CatalogLock.Release(); }
    }

    internal static string StoredEdition(string md5, string label)
        => ReadLabel(label)?.Edition ?? (md5.Length == 0 ? "" : _catalog?.FirstOrDefault(item =>
            item.Md5.Length > 0 && item.Md5.Equals(md5, StringComparison.OrdinalIgnoreCase))?.Edition ?? "");

    internal static string StoredVersion(string md5, string storedVersion)
        => md5.Length == 0 ? storedVersion : _catalog?.FirstOrDefault(item => item.Md5.Length > 0
            && item.Md5.Equals(md5, StringComparison.OrdinalIgnoreCase))?.Version ?? storedVersion;

    internal static string StoredBaseVersion(string md5) => FindStoredHash(md5)?.BaseVersion ?? "";

    internal static string StoredAuthor(string md5, string label)
    {
        var exact = FindStoredHash(md5);
        var identity = ReadLabel(label);
        if (!string.IsNullOrEmpty(exact?.Author)) return exact.Author;
        if (!string.IsNullOrEmpty(identity?.Author)) return identity.Author;
        return GameMetadata(exact?.Edition ?? (identity?.VerifiedEdition == true ? identity.Edition : ""))?.Author ?? "";
    }

    internal static string StoredDescription(string md5, string label)
    {
        var identity = ReadLabel(label);
        var edition = FindStoredHash(md5)?.Edition ?? (identity?.VerifiedEdition == true ? identity.Edition : "");
        return GameMetadata(edition)?.Description ?? "";
    }

    internal static string StoredVersionNotes(string md5, long size, string language) =>
        _versionNotes.TryGetValue((md5.ToUpperInvariant(), size), out var note)
            ? language == "de-DE" ? note.De : note.En
            : "";

    private static IwadHashEntry? FindStoredHash(string md5) =>
        md5.Length == 0 ? null : _catalog?.FirstOrDefault(item => item.Md5.Equals(md5, StringComparison.OrdinalIgnoreCase));

    private static IdentityGame? GameMetadata(string edition) =>
        edition.Length == 0 ? null : _identities?.Games?.FirstOrDefault(game =>
            game.Editions.Contains(edition, StringComparer.OrdinalIgnoreCase));

    internal static (PublicationDate? ReleaseDate, int? MapCount, IReadOnlyList<string>? MapNames) StoredReleaseMetadata(
        string md5, long size, string label, string version)
    {
        if (md5.Length == 0 || _catalog is null) return default;
        var match = _catalog.FirstOrDefault(item => item.Md5.Length > 0
            && item.Md5.Equals(md5, StringComparison.OrdinalIgnoreCase)
            && (size <= 0 || item.Size <= 0 || item.Size == size));
        if (match is null && ReadLabel(label) is { } identity)
        {
            // Old SHA-1-only detections saved their catalog source, edition and version.
            // Require an unambiguous match and never use structural UZDoom identities.
            var possible = _catalog.Where(item => item.Md5.Length == 0 && item.Sha1.Length > 0
                && item.Edition == identity.Edition && item.Label == identity.Source && item.Version == version)
                .Take(2).ToArray();
            if (possible.Length == 1) match = possible[0];
        }
        return match is null ? default : (PublicationDate.ParseIso(match.ReleaseDate), match.MapCount, match.MapNames);
    }

    internal static (string Key, int? Order, string Label) StoredGrouping(string md5, string label, string version = "")
    {
        if (md5.Length == 0 && label.Length == 0) return ("", null, "");
        var match = md5.Length == 0 ? null : _catalog?.FirstOrDefault(item => item.Md5.Length > 0 && item.Md5.Equals(md5, StringComparison.OrdinalIgnoreCase));
        var identity = ReadLabel(label);
        // Earlier SHA-1-only imports retain the catalog source and exact edition
        // in their identity label. Structural recognition uses a different source.
        if (match is null && md5.Length > 0 && identity is not null)
            match = _catalog?.FirstOrDefault(item => item.Md5.Length == 0
                && item.Edition == identity.Edition && item.Label == identity.Source
                && item.Version == version);
        return match is not null ? (match.GroupEdition, match.ReleaseOrder, match.GroupVersionLabel)
            : (identity?.GroupEdition ?? "", identity?.ReleaseOrder, "");
    }

    internal static string RequiredBase(string fileName, string md5, string label)
    {
        var required = ReadLabel(label)?.Required ?? _catalog?.FirstOrDefault(item =>
            item.Md5.Length > 0 && item.Md5.Equals(md5, StringComparison.OrdinalIgnoreCase))?.Required ?? "";
        if (required.Length > 0) return required;
        return Path.GetFileName(fileName).ToUpperInvariant() switch
        {
            "HEXDD.WAD" => "Hexen: Beyond Heretic",
            "SVE.WAD" => "Strife: Quest for the Sigil",
            _ => "",
        };
    }

    internal static bool IsBase(string fileName, string md5, string label, string required)
    {
        var edition = StoredEdition(md5, label);
        // Demo IWADs cannot satisfy the full-game dependency.
        return required switch
        {
            "Hexen: Beyond Heretic" => (edition is "Hexen" or "Hexen: Beyond Heretic")
                || (edition.Length == 0 && Path.GetFileName(fileName).Equals("HEXEN.WAD", StringComparison.OrdinalIgnoreCase)),
            "Strife: Quest for the Sigil" => edition == required
                || (edition.Length == 0 && Path.GetFileName(fileName).Equals("STRIFE1.WAD", StringComparison.OrdinalIgnoreCase)),
            _ => edition.Equals(required, StringComparison.OrdinalIgnoreCase),
        };
    }

    // These are display names. Keep stored editions and group keys stable.
    internal static string DisplayTitle(string title, bool groupHeader = false) => title switch
    {
        "Doom Registered" => "Doom (Registered)",
        "Doom Shareware" => "Doom (Shareware)",
        "Heretic" when !groupHeader => "Heretic (Registered)",
        "Heretic Registered" => "Heretic (Registered)",
        "Heretic Shareware" => "Heretic (Shareware)",
        "Heretic Wide Area Beta" => "Heretic",
        "Hacx" or "Hacx 2.0" or "Hacx: Twitch’n Kill" => "Hacx: Twitch'n Kill",
        "Hexen" or "Hexen Beta" or "Hexen Mac" or "Hexen Demo" or "Hexen (Demo)" => "Hexen: Beyond Heretic",
        "Hexen - Beyond Heretic (Beta) Shareware" or "Hexen - Beyond Heretic (Mac Edition) Shareware" =>
            "Hexen: Beyond Heretic (Shareware)",
        "Hexen: Deathkings" or "Hexen - Deathkings of the Dark Citadel" => "Hexen: Deathkings of the Dark Citadel",
        "Strife" or "Strife: Teaser (Old Version)" or "Strife: Teaser (New Version)" => "Strife: Quest for the Sigil",
        "Strife - Veteran Edition" => "Strife: Veteran Edition",
        _ => title,
    };

    internal static string WithBaseVersion(string label, string baseVersion)
    {
        if (baseVersion.Length == 0) return label;
        var prefix = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "Basis" : "Base";
        var basis = $"{prefix} {baseVersion}";
        return label.Length == 0 ? basis : $"{label} · {basis}";
    }

    internal static string DisplayVersion(string edition, string version, string baseVersion = "")
    {
        var release = baseVersion.Length == 0 ? version : "";
        var label = edition switch
        {
            "Heretic Wide Area Beta" or "Hexen Beta" or "Hexen - Beyond Heretic (Beta) Shareware" => "Beta",
            "Hexen Mac" or "Hexen - Beyond Heretic (Mac Edition) Shareware" => "Mac",
            "Hexen Demo" => release.Length == 0 ? "Demo" : release + " (Demo)",
            "Strife: Teaser (Old Version)" => "Teaser 1.0",
            "Strife: Teaser (New Version)" => "Teaser 1.1",
            _ => release,
        };
        return WithBaseVersion(label, baseVersion);
    }

    internal static string IdentitySuffix(string title, string edition, string version, string baseVersion = "")
    {
        static string Normalize(string value)
        {
            var kind = new string(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
            return kind switch
            {
                "DOOMIIHELLONEARTH" => "DOOMII",
                "FINALDOOMTHEPLUTONIAEXPERIMENT" or "FINALDOOMPLUTONIAEXPERIMENT" => "FINALDOOMPLUTONIA",
                "HERETICREGISTERED" => "HERETIC",
                "HACX20" or "HACX" => "HACXTWITCHNKILL",
                "HEXEN" => "HEXENBEYONDHERETIC",
                _ => kind,
            };
        }
        var displayEdition = DisplayTitle(edition);
        var identity = edition.Length == 0 || Normalize(DisplayTitle(title)) == Normalize(displayEdition) ? "" : displayEdition;
        return string.Join(" ", new[] { identity, DisplayVersion(edition, version, baseVersion) }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    internal static (string Edition, string Version)? IdentifyHash(string md5, string sha1, long size)
    {
        var entry = FindHash(md5, sha1, size);
        return entry is null ? null : (entry.Edition, entry.Version);
    }

    private static IwadHashEntry? FindHash(string md5, string sha1, long size) => _catalog!.FirstOrDefault(entry =>
        (entry.Size <= 0 || entry.Size == size)
        && (entry.Sha1.Length > 0 ? entry.Sha1.Equals(sha1, StringComparison.OrdinalIgnoreCase)
            : entry.Md5.Length > 0 && entry.Md5.Equals(md5, StringComparison.OrdinalIgnoreCase)));

    public static async Task<IwadVersionDetection> DetectAsync(string archivePath, string internalFileName, CancellationToken token)
    {
        await EnsureLoadedAsync(token);
        if (!File.Exists(archivePath)) throw new FileNotFoundException("Die konfigurierte IWAD-Datei wurde nicht gefunden.", archivePath);
        var requested = Path.GetFileName(DatabaseTextSanitizer.SingleLine(internalFileName));
        await using var stream = await OpenIwadStreamAsync(archivePath, requested, token);
        var fileName = requested.Length > 0 ? requested : Path.GetFileName(archivePath);
        var info = await InspectAsync(stream, fileName, token);
        return new(info.Known, info.Version, info.Edition, info.Md5, stream.Length, info.Label, info.BaseVersion);
    }

    internal static bool IsPayload(string path) => Path.GetExtension(path).ToLowerInvariant() is ".wad" or ".pk3" or ".ipk3";

    public static async Task<IReadOnlyList<IwadArchiveCandidate>> ScanArchiveAsync(string archivePath, CancellationToken token,
        bool forModScan = false)
    {
        archivePath = Path.GetFullPath(archivePath);
        if (!File.Exists(archivePath)) return [];
        await EnsureLoadedAsync(token);
        if (IsPayload(archivePath))
        {
            await using var input = File.OpenRead(archivePath);
            if (input.Length > MaximumSize) throw new InvalidDataException("IWAD exceeds the supported size.");
            var candidate = await ReadCandidateAsync(input, Path.GetFileName(archivePath), token);
            return candidate is null ? [] : [candidate];
        }
        using var archive = ArchiveFactory.OpenArchive(archivePath);
        var entries = archive.Entries.Where(entry => !entry.IsDirectory && IsPayload(entry.Key ?? "")).ToArray();
        var ambiguous = entries.GroupBy(entry => Path.GetFileName(entry.Key ?? ""), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<IwadArchiveCandidate>();
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Size <= 0 || entry.Size > MaximumSize) continue;
            await using var source = entry.OpenEntryStream();
            await using var copy = await CopyBoundedAsync(source, entry.Size, token);
            var candidate = await ReadCandidateAsync(copy, Path.GetFileName(entry.Key ?? ""), token);
            if (candidate is null) continue;
            if (ambiguous.Contains(candidate.InternalFileName))
                throw new InvalidDataException($"Der IWAD-Dateiname {candidate.InternalFileName} kommt mehrfach im Archiv vor. Bitte getrennte Archive verwenden.");
            result.Add(candidate);
        }
        if (forModScan && result.Count > 0 && await DeclaresDifferentBaseAsync(archive, result, token)) return [];
        return result;
    }

    private static async Task<bool> DeclaresDifferentBaseAsync(IArchive archive, IReadOnlyList<IwadArchiveCandidate> candidates,
        CancellationToken token)
    {
        var knownNames = _identities!.Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var includedNames = new HashSet<string>(candidates.Select(candidate => candidate.InternalFileName), StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            var group = GameMetadata(candidate.SuggestedName)?.GroupEdition;
            var aliases = _identities.Rules.Where(rule => rule.Edition.Equals(candidate.SuggestedName, StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(group) && group == GameMetadata(rule.Edition)?.GroupEdition).SelectMany(rule => rule.Names).ToArray();
            if (aliases.Length == 0 && !knownNames.Contains(candidate.InternalFileName)) return false;
            includedNames.UnionWith(aliases);
        }

        var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        async Task ReadGameInfoAsync(Stream stream)
        {
            using var reader = new StreamReader(stream);
            var file = Regex.Match(await reader.ReadToEndAsync(token),
                "^\\s*IWAD\\s*=\\s*\"([a-z0-9_.-]+\\.(?:wad|pk3|ipk3))\"[ \\t]*(?://[^\\r\\n]*)?\\r?$",
                RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
            if (file.Success && knownNames.Contains(file.Groups[1].Value)) required.Add(file.Groups[1].Value);
        }
        static bool IsGameInfo(string? name) => string.Equals(name, "GAMEINFO", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "GAMEINFO.TXT", StringComparison.OrdinalIgnoreCase);

        foreach (var entry in archive.Entries.Where(entry => !entry.IsDirectory && entry.Size > 0))
        {
            token.ThrowIfCancellationRequested();
            if (entry.Size <= 64 * 1024 && IsGameInfo(entry.Key))
            {
                await ReadGameInfoAsync(entry.OpenEntryStream());
                continue;
            }
            if (entry.Size > 64L * 1024 * 1024 || !string.Equals(Path.GetExtension(entry.Key), ".pk3", StringComparison.OrdinalIgnoreCase)
                || includedNames.Contains(Path.GetFileName(entry.Key ?? string.Empty))) continue;
            await using var source = entry.OpenEntryStream();
            await using var payload = await CopyBoundedAsync(source, entry.Size, token);
            using var package = ArchiveFactory.OpenArchive(payload);
            foreach (var info in package.Entries.Where(info => !info.IsDirectory && IsGameInfo(info.Key) && info.Size is > 0 and <= 65536))
                await ReadGameInfoAsync(info.OpenEntryStream());
        }

        // A conversion may contain a genuine IWAD as input and still explicitly
        // require another base. Keep that bundle intact in Mods during discovery.
        return required.Count > 0 && !required.Overlaps(includedNames);
    }

    private static async Task<IwadArchiveCandidate?> ReadCandidateAsync(Stream input, string fileName, CancellationToken token)
    {
        if (input.Length < 12 || fileName.Equals("VOICES.WAD", StringComparison.OrdinalIgnoreCase)) return null;
        var info = await InspectAsync(input, fileName, token);
        return info.IsIwad ? new(fileName, info.Edition.Length > 0 ? info.Edition : Path.GetFileNameWithoutExtension(fileName),
            info.Version, info.Md5, input.Length, info.Label) : null;
    }

    private static async Task<Inspection> InspectAsync(Stream input, string fileName, CancellationToken token)
    {
        input.Position = 0;
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var buffer = new byte[81920]; int read;
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        { md5.AppendData(buffer, 0, read); sha1.AppendData(buffer, 0, read); }
        var digest = Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant();
        var sha = Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant();
        var match = FindHash(digest, sha, input.Length);
        if (match is not null)
            return new(true, true, match.Edition, match.Version, digest, MakeLabel(match.Edition, match.Required,
                match.Label, match.Author, match.GroupEdition, match.ReleaseOrder, verifiedEdition: true), match.BaseVersion);
        input.Position = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var iwadHeader = false; string customName = "";
        if (Path.GetExtension(fileName).Equals(".wad", StringComparison.OrdinalIgnoreCase))
        {
            var header = new byte[12];
            if (input.Length < header.Length) return new(false, false, "", "", digest, "");
            await input.ReadExactlyAsync(header, token);
            var magic = Encoding.ASCII.GetString(header, 0, 4);
            iwadHeader = magic == "IWAD";
            var count = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
            var offset = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8));
            if ((iwadHeader || magic == "PWAD") && count is >= 0 and <= 1_000_000
                && offset >= 12 && offset + 16L * count <= input.Length)
            {
                input.Position = offset;
                var directory = new byte[count * 16]; await input.ReadExactlyAsync(directory, token);
                for (var index = 0; index < count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    var entryOffset = BinaryPrimitives.ReadInt32LittleEndian(directory.AsSpan(index * 16));
                    var length = BinaryPrimitives.ReadInt32LittleEndian(directory.AsSpan(index * 16 + 4));
                    // Legacy editors may leave an arbitrary offset in a marker with no payload.
                    if (length < 0 || (length > 0 && (entryOffset < 0 || entryOffset + (long)length > input.Length)))
                        throw new InvalidDataException("Invalid IWAD lump directory.");
                    names.Add(Encoding.ASCII.GetString(directory, index * 16 + 8, 8).TrimEnd('\0'));
                }
            }
        }
        else
        {
            // PK3 is commonly ZIP, but some mods use 7-Zip data with the same extension.
            using var package = ArchiveFactory.OpenArchive(input, new ReaderOptions { LeaveStreamOpen = true });
            var entries = package.Entries.Take(100_001).ToArray();
            if (entries.Length > 100_000) throw new InvalidDataException("Too many IWAD package entries.");
            foreach (var entry in entries.Where(entry => !entry.IsDirectory && !string.IsNullOrEmpty(entry.Key)))
                names.Add(Path.GetFileNameWithoutExtension(entry.Key!));
            var metadata = entries.FirstOrDefault(entry => !entry.IsDirectory && string.Equals(entry.Key, "IWADINFO", StringComparison.OrdinalIgnoreCase));
            if (metadata is not null && metadata.Size is > 0 and <= 65536)
            {
                using var reader = new StreamReader(metadata.OpenEntryStream());
                var text = (await reader.ReadToEndAsync(token));
                // IWADINFO belongs to the package; only its name is used, never a guessed release version.
                var block = Regex.Match(text, @"\bIWad\s*\{([^{}]*)\}", RegexOptions.IgnoreCase);
                if (block.Success && Regex.IsMatch(block.Groups[1].Value, @"\bGame\s*=", RegexOptions.IgnoreCase))
                    customName = DatabaseTextSanitizer.SingleLine(Regex.Match(block.Groups[1].Value,
                        "\\bName\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase).Groups[1].Value);
            }
        }
        // Mods routinely ship the same maps, textures and palettes as base games.
        // Beyond an exact fingerprint, apply signatures only to declared base packages.
        var isIpk3 = Path.GetExtension(fileName).Equals(".ipk3", StringComparison.OrdinalIgnoreCase);
        var rule = iwadHeader || (isIpk3 && customName.Length == 0)
            ? _identities!.Rules.FirstOrDefault(rule => rule.MustContain.Length > (iwadHeader ? 0 : 1)
                && rule.MustContain.All(names.Contains))
            : null;
        var edition = rule?.Edition ?? customName;
        var verifiedEdition = rule is { MustContain.Length: > 1 };
        // Some resource patches use an IWAD header for sprite replacement in vanilla ports.
        var spritePatch = iwadHeader && rule is null && (names.Contains("S_START") || names.Contains("SS_START"))
            && !names.Contains("THINGS") && !names.Contains("TEXTMAP") && !names.Contains("PLAYPAL") && !names.Contains("COLORMAP");
        return new((iwadHeader && !spritePatch) || rule is not null || customName.Length > 0, false, edition, "", digest,
             edition.Length == 0 ? "" : MakeLabel(edition, rule?.Required ?? "", _identities!.Source,
                groupEdition: verifiedEdition ? GameMetadata(edition)?.GroupEdition ?? "" : "",
                verifiedEdition: verifiedEdition));
    }

    private static string MakeLabel(string edition, string required, string source, string author = "",
        string groupEdition = "", int? releaseOrder = null, bool verifiedEdition = false)
        => LabelPrefix + JsonSerializer.Serialize(new IdentityLabel(edition, required, source, author, groupEdition, releaseOrder, verifiedEdition));
    private static IdentityLabel? ReadLabel(string label)
    {
        if (!label.StartsWith(LabelPrefix, StringComparison.Ordinal)) return null;
        try { return JsonSerializer.Deserialize<IdentityLabel>(label[LabelPrefix.Length..], JsonOptions); }
        catch (JsonException) { return null; }
    }

    private static async Task<Stream> CopyBoundedAsync(Stream source, long size, CancellationToken token)
    {
        if (size < 0 || size > MaximumSize) throw new InvalidDataException("IWAD exceeds the supported size.");
        Stream copy = size <= 16L * 1024 * 1024 ? new MemoryStream((int)size)
            : new FileStream(Path.Combine(Path.GetTempPath(), "DL667-iwad-" + Guid.NewGuid().ToString("N") + ".tmp"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            var buffer = new byte[81920]; int read;
            while ((read = await source.ReadAsync(buffer, token)) > 0)
            {
                if (copy.Length + read > size) throw new InvalidDataException("IWAD exceeds its declared size.");
                await copy.WriteAsync(buffer.AsMemory(0, read), token);
            }
            if (copy.Length != size) throw new InvalidDataException("Incomplete IWAD archive entry.");
            copy.Position = 0; return copy;
        }
        catch { copy.Dispose(); throw; }
    }

    internal static async Task<Stream> OpenIwadStreamAsync(string path, string requested, CancellationToken token)
    {
        if (IsPayload(path)) return File.OpenRead(path);
        using var archive = ArchiveFactory.OpenArchive(path);
        var entries = archive.Entries.Where(entry => !entry.IsDirectory && (requested.Length == 0
            ? IsPayload(entry.Key ?? "") : Path.GetFileName(entry.Key ?? "").Equals(requested, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (entries.Length != 1) throw new InvalidDataException("Das Archiv muss genau eine eindeutig benannte IWAD-Datei enthalten.");
        await using var source = entries[0].OpenEntryStream();
        return await CopyBoundedAsync(source, entries[0].Size, token);
    }

    private sealed record IwadHashEntry(string Md5, long Size, string Version, string Edition, string Label,
        string Sha1 = "", string Format = "wad", string Required = "", string Author = "", string AuthorSource = "",
        string GroupEdition = "", int? ReleaseOrder = null, string GroupVersionLabel = "",
        string? ReleaseDate = null, int? MapCount = null, string[]? MapNames = null, string BaseVersion = "");
    private sealed record IdentityCatalog(string Source, string[] Names, IdentityRule[] Rules, IdentityGame[]? Games);
    private sealed record IdentityRule(string Edition, string[] Names, string[] MustContain, string Required);
    private sealed record IdentityGame(string[] Editions, string Author, string Description, string GroupEdition = "");
    private sealed record IwadVersionNote(string Md5, long Size, string De, string En);
    private sealed record IdentityLabel(string Edition, string Required, string Source, string Author = "",
        string GroupEdition = "", int? ReleaseOrder = null, bool VerifiedEdition = false);
    private sealed record Inspection(bool IsIwad, bool Known, string Edition, string Version, string Md5, string Label,
        string BaseVersion = "");
}
