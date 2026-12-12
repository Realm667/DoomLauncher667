using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using DoomLauncher.WinUI.Models;
using Microsoft.Data.Sqlite;

namespace DoomLauncher.WinUI.Services;

public sealed class IdGamesService : IIdGamesService, IDisposable
{
    private const string DefaultApi =
        "https://www.doomworld.com/idgames/api/api.php";
    private static readonly TimeSpan DiscoverDetailBudget = TimeSpan.FromSeconds(8);
    private readonly IDoomLauncherDatabaseLocator _databaseLocator;
    private readonly HttpClient _httpClient;
    private readonly Func<Uri, bool, CancellationToken, Task<string?>>? _browserRequest;
    private readonly ConcurrentDictionary<string, byte> _browserHosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, IdGamesItem> _detailCache = new();

    public IdGamesService(IDoomLauncherDatabaseLocator databaseLocator) : this(databaseLocator, new HttpClient())
    {
    }

    internal IdGamesService(IDoomLauncherDatabaseLocator databaseLocator, HttpClient httpClient,
        Func<Uri, bool, CancellationToken, Task<string?>>? browserRequest = null)
    {
        _databaseLocator = databaseLocator;
        _httpClient = httpClient;
        _browserRequest = browserRequest;
        _httpClient.Timeout = TimeSpan.FromSeconds(30);
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue(
                "DoomLauncher-667",
                AppVersion.Current));
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public Task<IReadOnlyList<IdGamesItem>> GetLatestAsync(
        int limit,
        CancellationToken cancellationToken = default) =>
        QueryListingsAsync(
            $"action=latestfiles&limit={Math.Clamp(limit, 1, 100)}&out=json",
            cancellationToken,
            allowIncomplete: true);

    public async Task<IdGamesItem?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        if (_detailCache.TryGetValue(id, out var cached))
            return cached;

        var settings = await LoadSettingsAsync(cancellationToken);
        var item = await GetDetailedItemAsync(
            settings.ApiUrl,
            id,
            cancellationToken);
        if (item is not null)
            _detailCache[id] = item;
        return item;
    }

    public async Task<IdGamesItem?> RefreshByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        _detailCache.TryRemove(id, out _);
        return await GetByIdAsync(id, cancellationToken);
    }

    private async Task<IdGamesItem?> GetDetailedItemAsync(
        string apiUrl,
        int id,
        CancellationToken cancellationToken,
        bool interactive = true)
    {
        var requestUri = $"{apiUrl}?action=get&id={id}&out=json";
        using var document = await GetApiDocumentAsync(requestUri, interactive, cancellationToken);
        if (!document.RootElement.TryGetProperty("content", out var content))
            return null;

        var file = content.TryGetProperty("file", out var nestedFile)
            ? nestedFile
            : content;
        var result = new List<IdGamesItem>(1);
        if (file.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in file.EnumerateArray())
                AddFile(result, entry, allowIncomplete: false);
        }
        else
        {
            AddFile(result, file, allowIncomplete: false);
        }
        return result.SingleOrDefault();
    }

    public Task<IReadOnlyList<IdGamesItem>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        query = query.Trim();
        return query.Length < 3
            ? Task.FromResult<IReadOnlyList<IdGamesItem>>([])
            : QueryListingsAsync(
                $"action=search&type=title&query={Uri.EscapeDataString(query)}&out=json",
                cancellationToken);
    }

    public async Task<IReadOnlyList<IdGamesItem>> FindMatchesAsync(
        string fileName,
        string title,
        CancellationToken cancellationToken = default)
    {
        var archiveName = Path.GetFileName(fileName);
        var archiveStem = Path.GetFileNameWithoutExtension(archiveName);
        var candidates = new List<IdGamesItem>();
        var simplifiedStem = SimplifyArchiveStem(archiveStem);
        foreach (var fileQuery in new[] { archiveStem, simplifiedStem }
                     .Where(query => query.Length >= 2)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            candidates.AddRange(await QueryAsync(
                $"action=search&type=filename&query={Uri.EscapeDataString(fileQuery)}&out=json",
                cancellationToken));
        }
        var simplifiedTitle = SimplifyTitle(title);
        foreach (var titleQuery in new[] { title.Trim(), simplifiedTitle }
                     .Where(query => query.Length >= 3)
                     .Distinct(StringComparer.CurrentCultureIgnoreCase))
        {
            candidates.AddRange(await QueryAsync(
                $"action=search&type=title&query={Uri.EscapeDataString(titleQuery)}&out=json",
                cancellationToken));
        }

        return candidates
            .DistinctBy(item => item.Id)
            .OrderByDescending(item => item.FileName.Equals(
                archiveName,
                StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => item.Title.Equals(
                title,
                StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(item => SimplifyArchiveStem(
                Path.GetFileNameWithoutExtension(item.FileName)).Equals(
                    simplifiedStem,
                    StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => SimplifyTitle(item.Title).Equals(
                simplifiedTitle,
                StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(item => item.ReleaseDate)
            .Take(20)
            .ToArray();
    }

    private static string SimplifyArchiveStem(string value) =>
        Regex.Replace(
            value.Trim(),
            @"(?:[_\-.](?:(?:r?c|v|rev|beta)\d+(?:\.\d+)*|\d+(?:\.\d+)*))+$",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string SimplifyTitle(string value)
    {
        var result = value.Trim();
        var quotedBy = Regex.Match(
            result,
            @"^[""“”](?<title>.+?)[""“”]\s+by\s+.+$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (quotedBy.Success)
            return quotedBy.Groups["title"].Value.Trim();
        result = result.Trim('"', '“', '”');
        return Regex.Replace(
            result,
            @"\s+by\s+[^:]+$",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
    }

    public async Task DownloadAsync(
        IdGamesItem item,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        bool alternateMirror = false)
    {
        var settings = await LoadSettingsAsync(cancellationToken);
        var directory = item.Directory.Replace('\\', '/').Trim('/');
        var segments = directory.Split('/', StringSplitOptions.RemoveEmptyEntries).Append(item.FileName);
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".." || segment.Contains('/') || segment.Contains('\\')))
            throw new InvalidDataException("Invalid /idgames archive path.");

        var relativePath = string.Join('/', segments.Select(Uri.EscapeDataString));
        var path = await UrlArchiveDownload.DownloadIdGamesAsync(
            _httpClient, relativePath, Path.GetDirectoryName(Path.GetFullPath(destinationPath))!,
            progress, cancellationToken, alternateMirror ? UrlArchiveDownload.AlternateMirror : new Uri(settings.MirrorUrl), destinationPath);
        if (path is null)
            throw new HttpRequestException("The /idgames mirrors did not provide the requested archive.");
    }

    internal async Task<Uri> GetMirrorAsync(CancellationToken token) => new((await LoadSettingsAsync(token)).MirrorUrl);

    private async Task<IReadOnlyList<IdGamesItem>> QueryAsync(
        string query,
        CancellationToken cancellationToken)
    {
        var (items, apiUrl) = await GetListingsAsync(query, cancellationToken, allowIncomplete: false);
        return await EnrichMetadataAsync(apiUrl, items, cancellationToken);
    }

    private async Task<IReadOnlyList<IdGamesItem>> QueryListingsAsync(
        string query,
        CancellationToken cancellationToken,
        bool allowIncomplete = false) =>
        (await GetListingsAsync(query, cancellationToken, allowIncomplete)).Items;

    private async Task<(IReadOnlyList<IdGamesItem> Items, string ApiUrl)> GetListingsAsync(
        string query,
        CancellationToken cancellationToken,
        bool allowIncomplete)
    {
        var settings = await LoadSettingsAsync(cancellationToken);
        var requestUri = $"{settings.ApiUrl}?{query}";
        using var document = await GetApiDocumentAsync(requestUri, interactive: true, cancellationToken);

        if (!document.RootElement.TryGetProperty("content", out var content)
            || !content.TryGetProperty("file", out var files))
        {
            return ([], settings.ApiUrl);
        }

        var result = new List<IdGamesItem>();
        if (files.ValueKind == JsonValueKind.Array)
        {
            foreach (var file in files.EnumerateArray())
                AddFile(result, file, allowIncomplete);
        }
        else if (files.ValueKind == JsonValueKind.Object)
        {
            AddFile(result, files, allowIncomplete);
        }

        IReadOnlyList<IdGamesItem> selected = allowIncomplete
            ? result.Take(100).ToArray()
            : result
                .OrderByDescending(item => item.ReleaseDate)
                .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
                .Take(100)
                .ToArray();
        return (selected, settings.ApiUrl);
    }

    private async Task<JsonDocument> GetApiDocumentAsync(string url, bool interactive, CancellationToken token)
    {
        var uri = new Uri(url);
        var browserRequest = IsDoomworldApi(uri) ? _browserRequest : null;
        var preferBrowser = _browserHosts.ContainsKey(uri.Host);
        if (browserRequest is not null && preferBrowser)
        {
            var json = await browserRequest(uri, interactive, token);
            if (json is not null)
                return JsonDocument.Parse(json);
        }

        using var response = await _httpClient.GetAsync(uri, token);
        if (browserRequest is not null && !preferBrowser
            && (response.StatusCode == HttpStatusCode.Forbidden
                || response.Headers.TryGetValues("cf-mitigated", out var mitigations)
                    && mitigations.Contains("challenge", StringComparer.OrdinalIgnoreCase)))
        {
            var json = await browserRequest(uri, interactive, token);
            if (json is not null)
            {
                var document = JsonDocument.Parse(json);
                _browserHosts.TryAdd(uri.Host, 0);
                return document;
            }
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token);
    }

    private static bool IsDoomworldApi(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && uri.Host is "www.doomworld.com" or "doomworld.com"
        && uri.AbsolutePath == "/idgames/api/api.php";

    public async Task<IReadOnlyList<IdGamesItem>> EnrichDiscoverAsync(
        IReadOnlyList<IdGamesItem> items,
        IProgress<IdGamesDetailProgress> progress,
        CancellationToken cancellationToken = default)
    {
        var result = items.ToArray();
        var outstanding = new List<int>();
        for (var index = 0; index < result.Length; index++)
        {
            var item = result[index];
            if (item.Id <= 0 || (item.ReleaseDate.HasValue && item.HasRating
                && item.FileName.Length > 0 && item.Directory.Length > 0))
                continue;
            if (_detailCache.TryGetValue(item.Id, out var cached))
                result[index] = cached;
            else
                outstanding.Add(index);
        }
        if (outstanding.Count == 0)
            return result;

        var clock = Stopwatch.StartNew();
        progress.Report(new(0, outstanding.Count, null));
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(DiscoverDetailBudget);
        var completed = 0;
        try
        {
            var settings = await LoadSettingsAsync(budget.Token);
            await Parallel.ForEachAsync(outstanding, new ParallelOptions
            {
                MaxDegreeOfParallelism = 4,
                CancellationToken = budget.Token,
            }, async (index, token) =>
            {
                result[index] = await ResolveDetailsAsync(settings.ApiUrl, result[index], token);
                var done = Interlocked.Increment(ref completed);
                var elapsed = clock.Elapsed.TotalSeconds;
                var seconds = Math.Max(0, Math.Min(elapsed * (outstanding.Count - done) / done,
                    DiscoverDetailBudget.TotalSeconds - elapsed));
                progress.Report(new(done, outstanding.Count, TimeSpan.FromSeconds(seconds)));
            });
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The listing is usable even if one of its optional detail requests is slow.
        }
        return result;
    }

    private async Task<IReadOnlyList<IdGamesItem>> EnrichMetadataAsync(
        string apiUrl,
        IReadOnlyList<IdGamesItem> items,
        CancellationToken cancellationToken)
    {
        using var concurrency = new SemaphoreSlim(4);
        var tasks = items.Select(async item =>
        {
            if (item.Id <= 0
                || (item.ReleaseDate.HasValue && item.Rating > 0))
            {
                return item;
            }
            if (_detailCache.TryGetValue(item.Id, out var cached))
                return cached;
            await concurrency.WaitAsync(cancellationToken);
            try
            {
                return await ResolveDetailsAsync(apiUrl, item, cancellationToken);
            }
            finally
            {
                concurrency.Release();
            }
        });
        return await Task.WhenAll(tasks);
    }

    private async Task<IdGamesItem> ResolveDetailsAsync(
        string apiUrl, IdGamesItem item, CancellationToken cancellationToken)
    {
        if (_detailCache.TryGetValue(item.Id, out var cached))
            return cached;
        try
        {
            var detailed = await GetDetailedItemAsync(apiUrl, item.Id, cancellationToken, interactive: false);
            if (detailed is null)
                return item;
            _detailCache[item.Id] = detailed;
            return detailed;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or InvalidOperationException
            || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return item;
        }
    }

    private static void AddFile(
        ICollection<IdGamesItem> result,
        JsonElement file,
        bool allowIncomplete)
    {
        var fileName = GetString(file, "filename") ?? string.Empty;
        if ((!allowIncomplete && string.IsNullOrWhiteSpace(fileName))
            || (!string.IsNullOrWhiteSpace(fileName)
                && !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var title = DatabaseTextSanitizer.SingleLine(GetString(file, "title"));
        var hasRating = double.TryParse(GetString(file, "rating"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var rating) && double.IsFinite(rating) && rating >= 0;
        result.Add(new IdGamesItem
        {
            Id = GetInt32(file, "id"),
            Title = string.IsNullOrWhiteSpace(title)
                ? Path.GetFileNameWithoutExtension(fileName)
                : title,
            Author = DatabaseTextSanitizer.SingleLine(GetString(file, "author"))
                is { Length: > 0 } author ? author : "—",
            Description = DatabaseTextSanitizer.Multiline(
                (GetString(file, "description") ?? string.Empty)
                    .Replace("<br>", Environment.NewLine, StringComparison.OrdinalIgnoreCase)),
            FileName = fileName,
            Directory = GetString(file, "dir") ?? string.Empty,
            ReleaseDate = GetDate(file, "date"),
            Rating = hasRating ? rating : 0,
            HasRating = hasRating,
            SizeBytes = GetInt64(file, "size"),
        });
    }

    private async Task<IdGamesSettings> LoadSettingsAsync(
        CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databaseLocator.FindDatabase(),
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString());
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Name, Value
            FROM Configuration
            WHERE Name IN ('IdGamesUrl', 'ApiPage', 'MirrorUrl');
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            values[reader.GetString(0)] = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);

        var api = CombineApi(
            values.GetValueOrDefault("IdGamesUrl"),
            values.GetValueOrDefault("ApiPage"));
        var mirror = values.GetValueOrDefault("MirrorUrl");
        if (!Uri.TryCreate(mirror, UriKind.Absolute, out var mirrorUri)
            || mirrorUri.Scheme is not ("http" or "https"))
        {
            mirror = UrlArchiveDownload.DefaultIdGamesMirror;
        }
        else if (mirrorUri.Scheme == "http")
        {
            mirror = new UriBuilder(mirrorUri) { Scheme = "https", Port = -1 }.Uri.AbsoluteUri;
        }

        return new IdGamesSettings(api, EnsureTrailingSlash(mirror));
    }

    private static string CombineApi(string? root, string? page)
    {
        if (!Uri.TryCreate(root, UriKind.Absolute, out var rootUri))
            return DefaultApi;
        if (rootUri.Scheme == "http")
            rootUri = new UriBuilder(rootUri) { Scheme = "https", Port = -1 }.Uri;
        if (string.IsNullOrWhiteSpace(page))
            return DefaultApi;
        return new Uri(rootUri, page).AbsoluteUri;
    }

    private static string EnsureTrailingSlash(string value) =>
        value.EndsWith('/') ? value : value + "/";

    private static string? GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value)
            ? value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : value.ToString()
            : null;

    private static int GetInt32(JsonElement element, string property) =>
        int.TryParse(GetString(element, property), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static long GetInt64(JsonElement element, string property) =>
        long.TryParse(GetString(element, property), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static DateTime? GetDate(JsonElement element, string property) =>
        DateTime.TryParse(GetString(element, property), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal, out var value) ? value : null;

    public void Dispose() => _httpClient.Dispose();

    private sealed record IdGamesSettings(string ApiUrl, string MirrorUrl);
}
