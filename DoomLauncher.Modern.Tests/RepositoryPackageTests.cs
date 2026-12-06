using System.IO.Compression;
using DoomLauncher.WinUI.Services;

internal static class RepositoryPackageTests
{
    private sealed class ScanProgress : List<int>, IProgress<int>
    {
        public void Report(int value) => Add(value);
    }

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("dl667-package-test");
        try
        {
            var mod = Path.Combine(root.FullName, "renamed.wad");
            var bytes = new byte[524288];
            new Random(73).NextBytes(bytes);
            File.WriteAllBytes(mod, bytes);
            var crc = new SharpCompress.Compressors.Deflate.CRC32();
            crc.SlurpBlock(bytes, 0, bytes.Length);
            var member = new PackageMember(bytes.Length, unchecked((uint)crc.Crc32Result));
            var sampleEntry = new DiscoverEntry("Title", "Author", new(1, "test.zip", new string('0', 64), member.Size, member.Crc));
            var sampleCollection = new DiscoverCollection("year", "Year", [sampleEntry]);
            var repository = new InstalledPackageFiles();
            var sizes = new HashSet<long> { member.Size };
            var cache = Path.Combine(root.FullName, "installed.json");
            var progress = new ScanProgress();
            if (!repository.Installed([mod], sizes, default, cache, progress, [sampleCollection]).SetEquals([member]) || repository.CountInstalled(sampleCollection) != 1)
                throw new InvalidOperationException("Renamed package member missing.");
            if (progress[0] != 0 || progress[^1] != 100 || progress.Count < 3 || !progress.SequenceEqual(progress.Order()))
                throw new InvalidOperationException("Initial scan progress missing or out of order.");
            repository = new InstalledPackageFiles();
            repository.Load(cache);
            if (repository.Snapshot?.SetEquals([member]) != true || repository.CountInstalled(sampleCollection) != 1)
                throw new InvalidOperationException("Saved installation status missing after restart.");
            var library = new (string Path, int GameFileId, int? IdGamesId)[] { (mod, 12, null), (mod, 42, sampleEntry.Reference.Id) };
            if (repository.FindInstalledGameIds(sampleCollection, library, new HashSet<string>(), default)?.SetEquals([42]) != true
                || repository.FindInstalledGameIds(sampleCollection, library, new HashSet<string> { mod }, default) is not null)
                throw new InvalidOperationException("Installed collection membership did not resolve verified local files.");
            var missingEntry = sampleEntry with { Reference = sampleEntry.Reference with { Id = 2, ArchivePath = "missing.zip", Crc32 = member.Crc ^ 1 } };
            var partial = sampleCollection with { Entries = [sampleEntry, missingEntry] };
            var plan = repository.PlanInstall(partial, library, new HashSet<string>(), default);
            if (!plan.ExistingGameIds.SetEquals([42]) || !plan.Missing.Entries.SequenceEqual([missingEntry]))
                throw new InvalidOperationException("The install plan did not exclude the renamed, verified local mod.");
            var pendingPackage = Path.Combine(root.FullName, "missing-only.dl667pack");
            await DiscoverCatalog.WritePackageAsync(plan.Missing, pendingPackage, root.FullName, default);
            using (var pending = ZipFile.OpenRead(pendingPackage))
            using (var manifest = System.Text.Json.JsonDocument.Parse(pending.GetEntry("manifest.json")!.Open()))
            {
                var entry = manifest.RootElement.GetProperty("Entries").EnumerateArray().Single();
                if (entry.GetProperty("IdGamesId").GetInt32() != missingEntry.Reference.Id
                    || entry.GetProperty("Collections")[0].GetString() != partial.Name || pending.Entries.Count != 2)
                    throw new InvalidOperationException("The import package contained a download reference for an installed mod.");
            }
            var originalSnapshot = repository.Snapshot;
            var savedAt = File.GetLastWriteTimeUtc(cache);
            var renamed = sampleCollection with { Name = "Renamed", Entries = [sampleEntry with { Author = "Edited" }] };
            using (File.Open(mod, FileMode.Open, FileAccess.Read, FileShare.None))
                if (!ReferenceEquals(repository.Installed([mod], sizes, default, cache, collections: [renamed]), originalSnapshot)
                    || File.GetLastWriteTimeUtc(cache) != savedAt)
                    throw new InvalidOperationException("Unchanged file was not served from cache.");
            var other = sampleCollection with { Entries = [sampleEntry with { Reference = sampleEntry.Reference with { Crc32 = member.Crc ^ 1 } }] };
            repository.UpdateCollections([other], cache, default);
            if (repository.CountInstalled(other) != 0) throw new InvalidOperationException("Changed collection membership not invalidated.");
            repository.UpdateCollections([sampleCollection], cache, default);
            var originalTime = File.GetLastWriteTimeUtc(mod);
            bytes[0] ^= 0xff;
            File.WriteAllBytes(mod, bytes);
            File.SetLastWriteTimeUtc(mod, originalTime);
            if (repository.PlanInstall(partial, library, new HashSet<string> { mod }, default).Missing.Entries.Length != 2)
                throw new InvalidOperationException("The install plan treated a replaced archive as installed.");
            if (repository.Installed([mod], sizes, default, cache, collections: [sampleCollection],
                changedPaths: new HashSet<string> { mod }).Contains(member))
                throw new InvalidOperationException("Reported write with preserved metadata did not invalidate the fingerprint.");
            bytes[0] ^= 0xff;
            File.WriteAllBytes(mod, bytes);
            File.SetLastWriteTimeUtc(mod, DateTime.UtcNow.AddSeconds(-10));
            if (!repository.Installed([mod], sizes, default, cache, collections: [sampleCollection]).Contains(member) || repository.CountInstalled(sampleCollection) != 1)
                throw new InvalidOperationException("Same-size replacement with updated timestamp missed.");
            File.Delete(mod);
            if (repository.Installed([mod], sizes, default, cache).Count != 0)
                throw new InvalidOperationException("Deleted package member counted as installed.");
            repository = new InstalledPackageFiles();
            repository.Load(cache);
            if (repository.Snapshot?.Count != 0) throw new InvalidOperationException("Stale archive survived cache pruning.");
            File.WriteAllText(cache, "{");
            repository = new InstalledPackageFiles();
            repository.Load(cache);
            if (repository.Snapshot is not null) throw new InvalidOperationException("Corrupt snapshot accepted.");
            Console.WriteLine("PASS initial scan progress, persisted fingerprints, warm counts, cache invalidation and recovery");
            var legacy = Path.Combine(root.FullName, "legacy.json");
            File.WriteAllBytes(mod, bytes);
            File.WriteAllText(legacy, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
                { [mod] = new { Modified = File.GetLastWriteTimeUtc(mod), Member = member } }));
            var migrated = Path.Combine(root.FullName, "migrated.json");
            repository.Load(migrated, legacy);
            using (File.Open(mod, FileMode.Open, FileAccess.Read, FileShare.None))
                repository.Installed([mod], sizes, default, migrated, collections: [sampleCollection]);
            if (!File.Exists(migrated) || repository.CountInstalled(sampleCollection) != 1)
                throw new InvalidOperationException("Legacy fingerprints could not be reused to seed the collection counts.");
            using (var changes = new PackageArchiveChanges())
            {
                var tracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mod };
                var revision = changes.Observe(root.FullName, tracked);
                if (revision is null) throw new InvalidOperationException("Archive watcher unavailable in local test fixture.");
                File.WriteAllText(Path.Combine(root.FullName, "cover.txt"), "unrelated");
                await Task.Delay(150);
                if (changes.Observe(root.FullName, new(tracked, StringComparer.OrdinalIgnoreCase)) != revision)
                    throw new InvalidOperationException("Unrelated filesystem activity invalidated the cache.");
                File.Move(mod, mod + ".away");
                for (int i = 0; i < 100 && changes.Observe(root.FullName, tracked) == revision; i++) await Task.Delay(20);
                if (changes.Observe(root.FullName, tracked) == revision) throw new InvalidOperationException("Renamed file did not invalidate the cache.");
                if (changes.Observe(root.FullName, new(StringComparer.OrdinalIgnoreCase) { root.Parent!.FullName }) is not null)
                    throw new InvalidOperationException("Unwatched external file marked as monitored.");
            }
            Console.WriteLine("PASS collection totals survive restart, metadata edits reuse results, changed manifests and archives invalidate, legacy migration and watcher filtering");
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
