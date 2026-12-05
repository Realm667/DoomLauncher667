using System.IO.Compression;
using DoomLauncher.WinUI.Services;

internal static class RepositoryPackageTests
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("dl667-package-test");
        try
        {
            var mod = Path.Combine(root.FullName, "renamed.wad");
            var bytes = new byte[32768];
            new Random(73).NextBytes(bytes);
            File.WriteAllBytes(mod, bytes);
            var crc = new SharpCompress.Compressors.Deflate.CRC32();
            crc.SlurpBlock(bytes, 0, bytes.Length);
            var member = new PackageMember(bytes.Length, unchecked((uint)crc.Crc32Result));
            var repository = new InstalledPackageFiles();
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
            var years = DiscoverCatalogFeed.Parse(DiscoverCatalog.BuiltInFiles);
            var identities = new Dictionary<int, PackageArchiveReference>();
            foreach (var year in years)
            {
                var package = Path.Combine(root.FullName, year.Id + ".dl667pack");
                await DiscoverCatalog.WritePackageAsync(year, package, root.FullName, default);
                using var zip = ZipFile.OpenRead(package);
                using var manifest = System.Text.Json.JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open());
                var entries = manifest.RootElement.GetProperty("Entries").EnumerateArray().ToArray();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (entries.Length != year.Entries.Length || zip.Entries.Count != entries.Length + (year.Cover is null ? 1 : 2))
                    throw new Exception("Unexpected embedded content.");
                if (year.Cover is not null)
                {
                    var artwork = manifest.RootElement.GetProperty("Collections")[0].GetProperty("Artwork").GetString()!;
                    using var image = zip.GetEntry(artwork)!.Open();
                    var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(image));
                    if (hash != year.Cover.Sha256) throw new Exception("Exported collection cover differs from the catalog.");
                }
                foreach (var entry in entries)
                {
                    var path = entry.GetProperty("GameArchive").GetString()!;
                    var id = entry.GetProperty("IdGamesId").GetInt32();
                    var reference = await PackageArchiveReference.ReadAsync(zip, path, id, default);
                    if (!names.Add(Path.GetFileName(path)) || identities.TryGetValue(id, out var previous) && previous != reference ||
                        !entry.GetProperty("CatalogMetadataOnly").GetBoolean() ||
                        entry.GetProperty("Collections")[0].GetString() != year.Name)
                        throw new Exception("Inconsistent built-in collection.");
                    identities[id] = reference;
                }
            }
            await DiscoverCatalogFeedTests.RunAsync(root.FullName);
            Console.WriteLine($"PASS {years.Count} built-in collections, {years.Sum(year => year.Entries.Length)} references, {identities.Count} distinct archives, renamed, replaced and missing archives");
        }
        finally { root.Delete(recursive: true); }
    }
}
