using SharpCompress.Compressors.Deflate;
using System.Text.Json;

namespace DoomLauncher.WinUI.Services;

internal readonly record struct PackageMember(long Size, uint Crc);
internal sealed record CollectionInstallPlan(DiscoverCollection Missing, IReadOnlySet<int> ExistingGameIds);

internal sealed class InstalledPackageFiles
{
    private sealed record FileStamp(DateTime Modified, PackageMember Member);
    private sealed record CollectionCount(PackageMember[] Members, int Installed);
    private sealed record SavedStatus(Dictionary<string, FileStamp> Files, Dictionary<string, CollectionCount> Collections);
    private Dictionary<string, FileStamp> _files = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, CollectionCount> _counts = new();
    private bool _savePending;
    internal HashSet<PackageMember>? Snapshot { get; private set; }

    internal void Load(string cachePath, string? legacyPath = null)
    {
        try
        {
            var legacy = !File.Exists(cachePath);
            if (legacy && !File.Exists(legacyPath)) return;
            using var stream = File.OpenRead(legacy ? legacyPath! : cachePath);
            var saved = legacy
                ? new SavedStatus(JsonSerializer.Deserialize<Dictionary<string, FileStamp>>(stream)!, new())
                : JsonSerializer.Deserialize<SavedStatus>(stream);
            if (saved?.Files is null || saved.Collections is null ||
                saved.Files.Values.Any(value => value is null || value.Member.Size <= 0) ||
                saved.Collections.Values.Any(value => value?.Members is null || value.Installed < 0 || value.Installed > value.Members.Length)) return;
            _files = new(saved.Files, StringComparer.OrdinalIgnoreCase);
            _counts = saved.Collections;
            Snapshot = _files.Values.Select(value => value.Member).ToHashSet();
            _savePending = legacy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { System.Diagnostics.Trace.TraceWarning("Installed collection cache: {0}", ex.Message); }
    }

    private static void Save(string path, SavedStatus status)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, status);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private static PackageMember[] Members(DiscoverCollection collection) => collection.Entries
        .Select(entry => new PackageMember(entry.Reference.Size, entry.Reference.Crc32))
        .OrderBy(member => member.Size).ThenBy(member => member.Crc).ToArray();

    internal int CountInstalled(DiscoverCollection collection)
    {
        var members = Members(collection);
        if (_counts.TryGetValue(collection.Id, out var cached) && cached.Members.SequenceEqual(members))
            return cached.Installed;
        return Snapshot is { } known ? members.Count(known.Contains) : 0;
    }

    internal HashSet<int>? FindInstalledGameIds(DiscoverCollection collection,
        IReadOnlyList<(string Path, int GameFileId, int? IdGamesId)> library,
        IReadOnlySet<string> changedPaths, CancellationToken token)
    {
        var matches = FindInstalledEntries(collection, library, changedPaths, token);
        return matches.Count > 0 && matches.Count == collection.Entries.Length
            ? matches.Values.ToHashSet()
            : null;
    }

    internal CollectionInstallPlan PlanInstall(DiscoverCollection collection,
        IReadOnlyList<(string Path, int GameFileId, int? IdGamesId)> library,
        IReadOnlySet<string> changedPaths, CancellationToken token)
    {
        // Check the selected package against disk while leaving the shared catalog cache intact.
        var current = new InstalledPackageFiles { _files = _files };
        current.Installed(library.Select(game => game.Path).ToArray(),
            collection.Entries.Select(entry => entry.Reference.Size).ToHashSet(), token, changedPaths: changedPaths);
        var matches = current.FindInstalledEntries(collection, library, new HashSet<string>(StringComparer.OrdinalIgnoreCase), token);
        var missing = collection.Entries.Where(entry => !matches.ContainsKey(entry.Reference.Id)).ToArray();
        return new(collection with { Entries = missing }, matches.Values.ToHashSet());
    }

    private Dictionary<int, int> FindInstalledEntries(DiscoverCollection collection,
        IReadOnlyList<(string Path, int GameFileId, int? IdGamesId)> library,
        IReadOnlySet<string> changedPaths, CancellationToken token)
    {
        var files = _files;
        var candidates = library.Where(game => files.ContainsKey(game.Path) && !changedPaths.Contains(game.Path))
            .ToLookup(game => files[game.Path].Member);
        var ids = new Dictionary<int, int>();
        foreach (var entry in collection.Entries)
        {
            token.ThrowIfCancellationRequested();
            var reference = entry.Reference;
            var match = candidates[new PackageMember(reference.Size, reference.Crc32)]
                .OrderByDescending(game => game.IdGamesId == reference.Id).ThenBy(game => game.GameFileId)
                .FirstOrDefault(game =>
                {
                    var file = new FileInfo(game.Path);
                    return file.Exists && file.Length == reference.Size && file.LastWriteTimeUtc == files[game.Path].Modified;
                });
            if (match.Path is not null) ids[reference.Id] = match.GameFileId;
        }
        return ids;
    }

    private static List<FileInfo> Candidates(IReadOnlyList<string> paths, HashSet<long> sizes, CancellationToken token)
    {
        var matches = new List<FileInfo>();
        foreach (var group in paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(path => Path.GetDirectoryName(path)!, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            var names = group.ToHashSet(StringComparer.OrdinalIgnoreCase);
            // Directory listings also return length and write time, including on SMB shares.
            FileInfo[] files;
            try { files = new DirectoryInfo(group.Key).GetFiles(); }
            catch (DirectoryNotFoundException) { continue; }
            catch (UnauthorizedAccessException)
            {
                // Some shares allow opening known files without listing their parent.
                files = names.Select(path => new FileInfo(path)).ToArray();
            }
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                if (!names.Contains(file.FullName)) continue;
                try { if (sizes.Contains(file.Length)) matches.Add(file); }
                catch (FileNotFoundException) { }
            }
        }
        return matches;
    }

    internal HashSet<PackageMember> Installed(IReadOnlyList<string> paths, HashSet<long> sizes, CancellationToken token,
        string? cachePath = null, IProgress<int>? progress = null, IReadOnlyList<DiscoverCollection>? collections = null,
        IReadOnlySet<string>? changedPaths = null)
    {
        var candidates = Candidates(paths, sizes, token);
        var result = new HashSet<PackageMember>();
        var current = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        var changed = Snapshot is null;
        byte[]? buffer = null;
        var lastPercent = -1;
        void Report(double completed)
        {
            if (progress is null) return;
            var percent = candidates.Count == 0 ? 100 : (int)(100 * completed / candidates.Count);
            if (percent == lastPercent) return;
            lastPercent = percent;
            progress.Report(percent);
        }
        for (var index = 0; index < candidates.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            Report(index);
            var info = candidates[index];
            var path = info.FullName;
            if (!_files.TryGetValue(path, out var cached) || cached.Member.Size != info.Length || cached.Modified != info.LastWriteTimeUtc
                || changedPaths?.Contains(path) == true)
            {
                var crc = new CRC32();
                using var input = File.OpenRead(path);
                buffer ??= new byte[131072];
                int read;
                while ((read = input.Read(buffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    crc.SlurpBlock(buffer, 0, read);
                    Report(index + (double)input.Position / info.Length);
                }
                cached = new(info.LastWriteTimeUtc, new PackageMember(info.Length, unchecked((uint)crc.Crc32Result)));
                changed = true;
            }
            current[path] = cached;
            result.Add(cached.Member);
        }
        token.ThrowIfCancellationRequested();
        var installed = Commit(current, result, collections ?? [], changed, cachePath, token);
        Report(candidates.Count);
        return installed;
    }

    internal void UpdateCollections(IReadOnlyList<DiscoverCollection> collections, string path, CancellationToken token)
    {
        if (Snapshot is { } installed) Commit(_files, installed, collections, false, path, token);
    }

    private HashSet<PackageMember> Commit(Dictionary<string, FileStamp> current, HashSet<PackageMember> result,
        IReadOnlyList<DiscoverCollection> collections, bool changed, string? cachePath, CancellationToken token)
    {
        var changedMembers = new HashSet<PackageMember>(result);
        if (Snapshot is not null) changedMembers.SymmetricExceptWith(Snapshot);
        var counts = new Dictionary<string, CollectionCount>();
        foreach (var collection in collections)
        {
            token.ThrowIfCancellationRequested();
            var members = Members(collection);
            if (_counts.TryGetValue(collection.Id, out var cached) && cached.Members.SequenceEqual(members)
                && !changedMembers.Overlaps(members))
                counts.Add(collection.Id, cached);
            else
            {
                counts.Add(collection.Id, new(members, members.Count(result.Contains)));
                changed = true;
            }
        }
        _savePending |= changed || current.Count != _files.Count || counts.Count != _counts.Count;
        if (cachePath is not null && _savePending)
        {
            try { Save(cachePath, new(current, counts)); _savePending = false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning("Installed collection cache: {0}", ex.Message); }
        }
        _files = current;
        _counts = counts;
        if (Snapshot is null || changedMembers.Count != 0) Snapshot = result;
        return Snapshot;
    }
}
