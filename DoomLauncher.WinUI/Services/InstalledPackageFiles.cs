using SharpCompress.Compressors.Deflate;

namespace DoomLauncher.WinUI.Services;

internal readonly record struct PackageMember(long Size, uint Crc);

internal sealed class InstalledPackageFiles
{
    private readonly Dictionary<string, (DateTime Modified, PackageMember Member)> _files = new(StringComparer.OrdinalIgnoreCase);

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
}
