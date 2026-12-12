using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.Modern.Core.Launch;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI.ViewModels;

public sealed partial class MainViewModel
{
    private CancellationTokenSource? _discoverRequest;
    private IdGamesDetailProgress? _discoverProgress;

    public bool IsDiscoverProgressIndeterminate => _discoverProgress is null;
    public double DiscoverProgressValue => _discoverProgress is { Total: > 0 } progress
        ? progress.Completed * 100d / progress.Total
        : 0;
    public string DiscoverProgressText => _discoverProgress switch
    {
        { Remaining: { } remaining } progress => localization.Format(
            "IdGamesDetailProgressEta", progress.Completed, progress.Total, Math.Max(1, Math.Ceiling(remaining.TotalSeconds))),
        { } progress => localization.Format("IdGamesDetailProgress", progress.Completed, progress.Total),
        _ => localization.Get("IdGamesConnecting"),
    };

    private void SetDiscoverProgress(IdGamesDetailProgress? progress)
    {
        _discoverProgress = progress;
        OnPropertyChanged(nameof(IsDiscoverProgressIndeterminate));
        OnPropertyChanged(nameof(DiscoverProgressValue));
        OnPropertyChanged(nameof(DiscoverProgressText));
    }

    public async Task EnsureDiscoverLoadedAsync(
        CancellationToken cancellationToken = default)
    {
        if (_isDiscoverLoaded || IsDiscoverLoading)
            return;
        await LoadDiscoverAsync(string.Empty, DiscoverPageSize, append: false, cancellationToken);
    }

    public Task SearchDiscoverAsync(
        string query,
        CancellationToken cancellationToken = default) =>
        LoadDiscoverAsync(query.Trim(), DiscoverPageSize, append: false, cancellationToken);

    public Task LoadMoreDiscoverAsync(CancellationToken cancellationToken = default) =>
        CanLoadMoreDiscover
            ? LoadDiscoverAsync(_discoverQuery, Math.Min(_discoverLimit + DiscoverPageSize, 100), append: true, cancellationToken)
            : Task.CompletedTask;

    public async Task<int?> DownloadIdGamesItemAsync(
        IdGamesItem item,
        ImportFileConflictResolution conflictResolution = ImportFileConflictResolution.Fail,
        CancellationToken cancellationToken = default, bool alternateMirror = false,
        Action<double>? report = null, Action? beginImport = null)
    {
        if (!item.CanDownload)
            return null;

        string? temporaryDirectory = null;
        string? temporaryPath = null;
        var receiving = true;
        item.IsDownloading = true;
        IdGamesStatus = localization.Format("IdGamesDownloading", item.Title);
        try
        {
            IdGamesItem? detailedItem = null;
            if (item.Id > 0)
            {
                try
                {
                    detailedItem = await idGamesService.RefreshByIdAsync(
                        item.Id,
                        cancellationToken);
                }
                catch (Exception exception)
                    when (exception is not OperationCanceledException
                          && !string.IsNullOrWhiteSpace(item.FileName))
                {
                    // The fully populated Discover result is still a valid
                    // import source if the detail endpoint is temporarily down.
                }
            }
            var downloadItem = detailedItem ?? item;
            if (downloadItem is null
                || string.IsNullOrWhiteSpace(downloadItem.FileName))
            {
                throw new InvalidOperationException(
                    $"No downloadable /idgames archive was returned for ID {item.Id}.");
            }
            temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                $"DoomLauncher-download-{Guid.NewGuid():N}");
            Directory.CreateDirectory(temporaryDirectory);
            temporaryPath = Path.Combine(
                temporaryDirectory,
                Path.GetFileName(downloadItem.FileName));
            var progress = new Progress<double>(value =>
            {
                if (!receiving) return;
                report?.Invoke(value);
                IdGamesStatus = localization.Format(
                    "IdGamesDownloadProgress",
                    item.Title,
                    value);
            });
            await idGamesService.DownloadAsync(
                downloadItem,
                temporaryPath,
                progress,
                cancellationToken, alternateMirror);
            receiving = false;
            cancellationToken.ThrowIfCancellationRequested();
            beginImport?.Invoke();
            IdGamesStatus = localization.Get("UxCommit");
            var imported = await nativeLibraryService.ImportIdGamesAsync(
                downloadItem,
                temporaryPath,
                conflictResolution,
                cancellationToken);
            if (imported.WasSkipped)
            {
                IdGamesStatus = localization.Get("ImportSkipped");
                return null;
            }
            await ApplyIdGamesMetadataAsync(imported.GameFileId, downloadItem,
                downloadRemoteArtwork: false, progress: null, cancellationToken);
            item.IsDownloaded = true;
            item.LibraryGameFileId = imported.GameFileId;
            item.ActionText = localization.Get("OpenInLibrary");
            IdGamesStatus = localization.Format("IdGamesDownloaded", item.Title);
            await LoadCatalogAsync(
                forceRefresh: true,
                imported.GameFileId,
                cancellationToken);
            if (ActiveSection == LibrarySection.Discover) ShowLatestImports();
            return imported.ReusedExisting ? null : imported.GameFileId;
        }
        finally
        {
            receiving = false;
            item.IsDownloading = false;
            if (!string.IsNullOrWhiteSpace(temporaryDirectory)
                && Directory.Exists(temporaryDirectory))
            {
                try { Directory.Delete(temporaryDirectory, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.TraceWarning(e.Message); }
            }
        }
    }

    internal void SetDownloadStatus(string text) => IdGamesStatus = text;

    public Task<NativeImportConflict?> FindImportConflictAsync(
        string originalFileName,
        CancellationToken cancellationToken = default) =>
        nativeLibraryService.FindImportConflictAsync(
            originalFileName,
            cancellationToken);

    public async Task<string?> ResolveIdGamesArchiveFileNameAsync(
        IdGamesItem item,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(item.FileName))
            return Path.GetFileName(item.FileName);
        var resolved = await idGamesService.GetByIdAsync(item.Id, cancellationToken);
        return string.IsNullOrWhiteSpace(resolved?.FileName)
            ? null
            : Path.GetFileName(resolved.FileName);
    }

    private async Task LoadDiscoverAsync(
        string query,
        int limit,
        bool append,
        CancellationToken cancellationToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previous = _discoverRequest;
        _discoverRequest = request;
        previous?.Cancel();
        var token = request.Token;
        SetDiscoverProgress(null);
        IsDiscoverLoading = true;
        try
        {
            var listings = query.Length == 0
                ? await idGamesService.GetLatestAsync(limit, token)
                : append ? _discoverResults : await idGamesService.SearchAsync(query, token);
            token.ThrowIfCancellationRequested();
            var current = append && query.Length > 0 ? DiscoverItems.Count : 0;
            var page = listings.Skip(current).Take(limit - current).ToArray();
            var progress = new Progress<IdGamesDetailProgress>(value =>
            {
                if (ReferenceEquals(_discoverRequest, request) && !token.IsCancellationRequested
                    && value.Completed >= (_discoverProgress?.Completed ?? 0))
                    SetDiscoverProgress(value);
            });
            var resolved = await idGamesService.EnrichDiscoverAsync(page, progress, token);
            token.ThrowIfCancellationRequested();
            MarkDownloadedItems(resolved);
            if (current == 0)
                ReplaceItems(DiscoverItems, resolved);
            else
                foreach (var item in resolved)
                    DiscoverItems.Add(item);
            _discoverResults = listings;
            _discoverQuery = query;
            _discoverLimit = limit;
            _hasMoreDiscover = limit < 100 && (query.Length == 0 ? listings.Count >= limit : listings.Count > limit);
            NotifyDiscoverPagingChanged();
            _isDiscoverLoaded = query.Length == 0;
            IdGamesStatus = DiscoverItems.Count == 0
                ? localization.Get("IdGamesNoResults")
                : localization.Format("IdGamesResults", DiscoverItems.Count);
            UpdateSectionSummary();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(_discoverRequest, request))
                IdGamesStatus = localization.Format("IdGamesLoadFailed", GetInnermostMessage(exception));
        }
        finally
        {
            if (ReferenceEquals(_discoverRequest, request))
            {
                _discoverRequest = null;
                IsDiscoverLoading = false;
            }
        }
    }

    private void MarkDownloadedItems(IEnumerable<IdGamesItem> items)
    {
        var localById = _catalog
            .Where(game => game.IdGamesId.HasValue)
            .GroupBy(game => game.IdGamesId!.Value)
            .ToDictionary(group => group.Key, group => group.First());
        var localByFileName = _catalog
            .GroupBy(
                game => Path.GetFileName(game.FileName),
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.First(),
                StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var local = localById.GetValueOrDefault(item.Id);
            if (local is null
                && !string.IsNullOrWhiteSpace(item.FileName))
            {
                localByFileName.TryGetValue(
                    Path.GetFileName(item.FileName),
                    out local);
            }
            item.LibraryGameFileId = local?.GameFileId;
            item.IsDownloaded = local is not null;
            item.ActionText = localization.Get(
                item.IsDownloaded ? "OpenInLibrary" : "Download");
        }
    }

    private void NotifyDiscoverPagingChanged()
    {
        OnPropertyChanged(nameof(LoadMoreDiscoverVisibility));
        OnPropertyChanged(nameof(CanLoadMoreDiscover));
    }

}
