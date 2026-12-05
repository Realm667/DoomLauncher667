using System.IO.Compression;
using System.Text.Json;

namespace DoomLauncher.WinUI.Services;

internal sealed record DiscoverEntry(string Title, string Author, PackageArchiveReference Reference);
internal sealed record DiscoverCollection(string Id, string Name, DiscoverEntry[] Entries, DiscoverCover? Cover = null);
internal sealed record DiscoverCover(string Path, string Sha256);

internal static class DiscoverCatalog
{
    internal static IReadOnlyDictionary<string, byte[]> BuiltInFiles { get; } = LoadBuiltIns();

    private static Dictionary<string, byte[]> LoadBuiltIns()
    {
        const string prefix = "DoomLauncher667.Collections.";
        var assembly = typeof(DiscoverCatalog).Assembly;
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            files.Add(resource[prefix.Length..], bytes.ToArray());
        }
        return files;
    }

    internal static async Task WritePackageAsync(DiscoverCollection collection, string path, string coverCache, CancellationToken token)
    {
        var cover = await DiscoverCatalogFeed.ReadCoverAsync(collection, coverCache, token);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        string? artwork = null;
        if (cover is not null)
        {
            artwork = "collections/0001/artwork/" + Path.GetFileName(collection.Cover!.Path);
            using var image = zip.CreateEntry(artwork, CompressionLevel.NoCompression).Open();
            await image.WriteAsync(cover, token);
        }
        string[] collections = [collection.Name];
        var entries = collection.Entries.Select((item, index) =>
        {
            var reference = item.Reference;
            var separator = reference.ArchivePath.LastIndexOf('/');
            return new
            {
                GameArchive = reference.MemberName($"entries/{index + 1:D4}", reference.ArchivePath[(separator + 1)..]),
                item.Title, item.Author, IdGamesId = reference.Id,
                IdGamesDirectory = reference.ArchivePath[..(separator + 1)],
                CatalogMetadataOnly = true, Collections = collections
            };
        }).ToArray();
        for (var index = 0; index < entries.Length; index++)
        {
            using var member = zip.CreateEntry(entries[index].GameArchive).Open();
            await JsonSerializer.SerializeAsync(member, collection.Entries[index].Reference, cancellationToken: token);
        }
        using var manifest = zip.CreateEntry("manifest.json").Open();
        await JsonSerializer.SerializeAsync(manifest, new
        {
            FormatVersion = 4, Application = "Doom Launcher 667", CreatedAt = DateTime.UtcNow,
            ContainsPersonalMetadata = false, ContainsGeneralMetadata = true, ContainsCollections = true,
            ContainsScreenshots = false, ContainsTitleArtwork = false, Entries = entries,
            Collections = new[] { new { collection.Name, Artwork = artwork, ShowAsLibraryFilter = false } }
        }, cancellationToken: token);
    }
}
