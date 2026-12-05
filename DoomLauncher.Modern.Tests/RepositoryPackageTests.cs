using System.IO.Compression;
using DoomLauncher.WinUI.Services;

internal static class RepositoryPackageTests
{
    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("dl667-package-test");
        try
        {
            var mod = Path.Combine(root.FullName, "renamed.wad");
            var bytes = new byte[32768];
            new Random(73).NextBytes(bytes);
            File.WriteAllBytes(mod, bytes);
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                zip.CreateEntryFromFile(mod, "entries/0001/game/original.wad", CompressionLevel.NoCompression);
                zip.CreateEntry("entries/0001/artwork/cover.png");
                zip.CreateEntry("manifest.json");
            }
            var file = stream.ToArray();
            var start = file.Length - 512;
            var member = GitHubPackages.ReadDirectory(file[start..], start)!.Single();
            var repository = new GitHubPackages();
            var sizes = new HashSet<long> { member.Size };
            if (!repository.Installed([mod], sizes, default).SetEquals([member]))
                throw new InvalidOperationException("Renamed package member missing.");
            bytes[0] ^= 0xff;
            File.WriteAllBytes(mod, bytes);
            File.SetLastWriteTimeUtc(mod, DateTime.UtcNow.AddSeconds(-10));
            if (repository.Installed([mod], sizes, default).Contains(member))
                throw new InvalidOperationException("Same-size replacement matched original package member.");
            File.Delete(mod);
            if (repository.Installed([mod], sizes, default).Count != 0)
                throw new InvalidOperationException("Deleted package member counted as installed.");
            Console.WriteLine("PASS Discover package ZIP directory, renamed archives, same-size replacements and missing files");
        }
        finally { root.Delete(recursive: true); }
    }
}
