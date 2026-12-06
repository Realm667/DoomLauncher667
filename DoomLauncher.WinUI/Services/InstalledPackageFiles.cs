using SharpCompress.Compressors.Deflate;
using System.Text.Json;

namespace DoomLauncher.WinUI.Services;

internal readonly record struct PackageMember(long Size, uint Crc);

internal sealed class InstalledPackageFiles
{
    private sealed record FileStamp(DateTime Modified, PackageMember Member);
    private Dictionary<string, FileStamp> _files = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<PackageMember>? Snapshot { get; private set; }

    internal void Load(string cachePath)
    {
        try
        {
            if (!File.Exists(cachePath)) return;
            using var stream = File.OpenRead(cachePath);
            var files = JsonSerializer.Deserialize<Dictionary<string, FileStamp>>(stream);
            if (files is null || files.Values.Any(value => value is null || value.Member.Size <= 0)) return;
            _files = new(files, StringComparer.OrdinalIgnoreCase);
            Snapshot = _files.Values.Select(value => value.Member).ToHashSet();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { System.Diagnostics.Trace.TraceWarning("Installed collection cache: {0}", ex.Message); }
    }

    private static void Save(string path, Dictionary<string, FileStamp> files)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, files);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal HashSet<PackageMember> Installed(IReadOnlyList<string> paths, HashSet<long> sizes, CancellationToken token,
        string? cachePath = null, IProgress<int>? progress = null)
    {
        var result = new HashSet<PackageMember>();
        var current = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        var changed = Snapshot is null;
        var buffer = new byte[131072];
        var lastPercent = -1;
        void Report(double completed)
        {
            if (progress is null) return;
            var percent = paths.Count == 0 ? 100 : (int)(100 * completed / paths.Count);
            if (percent == lastPercent) return;
            lastPercent = percent;
            progress.Report(percent);
        }
        for (var index = 0; index < paths.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            Report(index);
            var path = paths[index];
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
                    Report(index + (double)input.Position / info.Length);
                }
                cached = new(info.LastWriteTimeUtc, new PackageMember(info.Length, unchecked((uint)crc.Crc32Result)));
                changed = true;
            }
            current[path] = cached;
            result.Add(cached.Member);
        }
        token.ThrowIfCancellationRequested();
        if (cachePath is not null && (changed || current.Count != _files.Count))
        {
            try { Save(cachePath, current); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning("Installed collection cache: {0}", ex.Message); }
        }
        _files = current;
        Snapshot = result;
        Report(paths.Count);
        return result;
    }
}
