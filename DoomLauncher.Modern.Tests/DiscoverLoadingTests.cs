using System.Collections.Concurrent;
using System.Net;
using DoomLauncher.WinUI.Services;
using Microsoft.Data.Sqlite;

internal static class DiscoverLoadingTests
{
    public static async Task RunAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"DoomLauncher-discover-{Guid.NewGuid():N}.sqlite");
        try
        {
            await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE Configuration(Name TEXT, Value TEXT);";
                await command.ExecuteNonQueryAsync();
            }

            var handler = new ListingHandler();
            using var service = new IdGamesService(new Locator(path), new HttpClient(handler));
            var listings = await service.SearchAsync("fixture");
            Check(listings.Count == 3 && handler.DetailIds.IsEmpty, "A Discover search loads listings in one request");
            var progress = new DetailProgress();
            var firstPage = await service.EnrichDiscoverAsync(listings.Take(2).ToArray(), progress);
            Check(firstPage[0].Rating == 0 && firstPage[1].FileName == "two.zip" && handler.DetailIds.SequenceEqual([2]),
                "A valid zero rating and off-page rows do not trigger Discover detail requests");
            Check(progress.Values.Select(value => (value.Completed, value.Total)).SequenceEqual([(0, 1), (1, 1)]),
                "Discover reports actual completed detail requests and their total");
            await service.EnrichDiscoverAsync(listings.Take(2).ToArray(), new DetailProgress());
            Check(handler.DetailIds.SequenceEqual([2]), "Discover reuses successful detail lookups");

            var latest = await service.GetLatestAsync(2);
            var withTimeout = await service.EnrichDiscoverAsync(latest, new DetailProgress());
            Check(withTimeout[0].FileName == "two.zip" && withTimeout[1].Title == "Slow title"
                && withTimeout[1].FileName.Length == 0 && handler.DetailIds.SequenceEqual([2, 4]),
                "A stalled Discover detail request falls back to the original listing");
            await VerifyBrowserFallbackAsync(path);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private static async Task VerifyBrowserFallbackAsync(string path)
    {
        var requests = new List<(string Query, bool Interactive)>();
        var blocked = new BlockedApiHandler();
        using var service = new IdGamesService(new Locator(path), new HttpClient(blocked), (uri, interactive, _) =>
        {
            requests.Add((uri.Query, interactive));
            const string item = """{"id":42,"title":"Fixture map","filename":"fixture.zip","dir":"levels/doom2/","rating":4.5,"date":"2026-04-03"}""";
            return Task.FromResult<string?>(uri.Query.Contains("action=get", StringComparison.Ordinal)
                ? """{"content":""" + item + "}"
                : """{"content":{"file":""" + item + "}}");
        });

        var latest = await service.GetLatestAsync(2);
        var matches = await service.FindMatchesAsync("fixture.zip", "Fixture map");
        var detail = await service.RefreshByIdAsync(42);
        Check(latest.Single().Id == 42 && matches.Single().Id == 42 && detail?.FileName == "fixture.zip"
            && requests.Count == 4 && requests.All(request => request.Interactive) && blocked.Requests == 1,
            "A 403 switches Discover and metadata queries to the same verified browser session");

        var challenged = new BlockedApiHandler(HttpStatusCode.ServiceUnavailable);
        using var cancelled = new IdGamesService(new Locator(path), new HttpClient(challenged), (_, _, token) =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult<string?>(null);
        });
        try
        {
            await cancelled.GetLatestAsync(1);
            throw new InvalidOperationException("The refused browser verification was treated as a successful response.");
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            Check(challenged.Requests == 1, "A declined challenge reports the original HTTP failure");
        }
    }

    private sealed class BlockedApiHandler(HttpStatusCode status = HttpStatusCode.Forbidden) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            var response = new HttpResponseMessage(status);
            if (status == HttpStatusCode.ServiceUnavailable)
                response.Headers.Add("cf-mitigated", "challenge");
            return Task.FromResult(response);
        }
    }

    private static void Check(bool success, string description)
    {
        if (!success) throw new InvalidOperationException(description);
        Console.WriteLine($"PASS {description}");
    }

    private sealed class Locator(string path) : IDoomLauncherDatabaseLocator
    {
        public string FindDatabase() => path;
    }

    private sealed class DetailProgress : IProgress<IdGamesDetailProgress>
    {
        public ConcurrentQueue<IdGamesDetailProgress> Values { get; } = new();
        public void Report(IdGamesDetailProgress value) => Values.Enqueue(value);
    }

    private sealed class ListingHandler : HttpMessageHandler
    {
        public ConcurrentQueue<int> DetailIds { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var query = request.RequestUri!.Query;
            if (query.Contains("action=search", StringComparison.Ordinal))
                return Json("""
                    {"content":{"file":[
                        {"id":1,"title":"Zero rating","filename":"one.zip","dir":"levels/","date":"2026-04-03","rating":0},
                        {"id":2,"title":"Details needed","filename":"two.zip","dir":"levels/","date":"2026-04-02"},
                        {"id":3,"title":"Off-page entry","filename":"three.zip","dir":"levels/","date":"2026-04-01"}
                    ]}}
                    """);
            if (query.Contains("action=latestfiles", StringComparison.Ordinal))
                return Json("""{"content":{"file":[{"id":2,"title":"Cached"},{"id":4,"title":"Slow title"}]}}""");
            if (query.Contains("&id=2&", StringComparison.Ordinal))
            {
                DetailIds.Enqueue(2);
                return Json("""{"content":{"id":2,"title":"Complete","filename":"two.zip","dir":"levels/","date":"2026-04-02","rating":0}}""");
            }
            if (query.Contains("&id=4&", StringComparison.Ordinal))
            {
                DetailIds.Enqueue(4);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            throw new InvalidOperationException("Unexpected /idgames request: " + query);
        }

        private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content) };
    }
}
