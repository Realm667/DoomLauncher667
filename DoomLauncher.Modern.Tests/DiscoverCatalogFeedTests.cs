using System.Net;
using System.Text.Json;
using DoomLauncher.WinUI.Services;

internal static class DiscoverCatalogFeedTests
{
    internal static async Task RunAsync(string directory)
    {
        var current = DiscoverCatalog.BuiltInFiles;
        var original = DiscoverCatalogFeed.Parse(current).First(collection => collection.Entries.Length >= 2);
        var revised = original with { Entries = original.Entries[..2] };
        var added = new DiscoverCollection("another-collection", "Another collection", [original.Entries[0]]);
        var files = new Dictionary<string, byte[]>(current)
        {
            [original.Id + ".json"] = JsonSerializer.SerializeToUtf8Bytes(revised),
            [added.Id + ".json"] = JsonSerializer.SerializeToUtf8Bytes(added)
        };
        var cache = Path.Combine(directory, "discover.json");
        var handler = new DirectoryHandler(files);
        using var client = new HttpClient(handler);
        var updated = await DiscoverCatalogFeed.RefreshAsync(current, cache, default, client);
        var offline = DiscoverCatalogFeed.Parse(await DiscoverCatalogFeed.LoadCacheAsync(cache, default));
        if (handler.Downloads != 2 || offline.Count != current.Count + 1 ||
            offline.Single(c => c.Id == revised.Id).Entries.Length != 2 || !offline.Any(c => c.Id == added.Id))
            throw new Exception("New and updated collections must be available offline under their stable IDs.");
        await DiscoverCatalogFeed.RefreshAsync(updated, cache, default, client);
        if (handler.Downloads != 2) throw new Exception("Unchanged manifests were downloaded again.");
        var invalid = added with { Entries = [added.Entries[0] with
            { Reference = added.Entries[0].Reference with { ArchivePath = "https://example.invalid/mod.zip" } }] };
        files[added.Id + ".json"] = JsonSerializer.SerializeToUtf8Bytes(invalid);
        try
        {
            await DiscoverCatalogFeed.RefreshAsync(updated, cache, default, client);
            throw new Exception("An external archive source was accepted.");
        }
        catch (InvalidDataException) { }
        var retained = await DiscoverCatalogFeed.LoadCacheAsync(cache, default);
        if (!retained[added.Id + ".json"].SequenceEqual(updated[added.Id + ".json"]))
            throw new Exception("A bad revision replaced the last working catalog.");
        Console.WriteLine("PASS startup catalog additions, revisions, unchanged files, /idgames restriction and offline cache");
    }

    private sealed class DirectoryHandler(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        internal int Downloads { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.Host == "api.github.com")
            {
                var items = files.Select(pair => new { type = "file", name = pair.Key, sha = DiscoverCatalogFeed.BlobId(pair.Value) });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(items)) });
            }
            if (request.RequestUri.Host != "raw.githubusercontent.com") throw new Exception("Unexpected collection host.");
            Downloads++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(files[request.RequestUri.Segments.Last()]) });
        }
    }
}
