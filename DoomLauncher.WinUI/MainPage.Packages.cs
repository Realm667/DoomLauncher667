using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private readonly InstalledPackageFiles _installedPackageFiles = new();
    private IReadOnlyList<DiscoverCollection> _availableCollections = DiscoverCatalogFeed.Parse(DiscoverCatalog.BuiltInFiles);
    private Task? _collectionFeedTask;
    private bool _usingOfflineCatalog;
    private bool _installedCacheLoaded;
    private IReadOnlyList<DiscoverCollection>? _displayedCollections;
    private readonly PackageArchiveChanges _archiveChanges = new();
    private long? _checkedArchiveRevision;
    private HashSet<long> _checkedSizes = [];
    private IReadOnlyList<DiscoverCollection>? _checkedCollections;

    private string CollectionCachePath => Path.Combine(Path.GetDirectoryName(_app.LibraryFeatures.DatabasePath)!,
        "Data", "Cache", "discover-collections.json");
    private string CollectionCoverCache => Path.Combine(Path.GetDirectoryName(CollectionCachePath)!, "DiscoverCovers");
    private string InstalledCachePath => Path.Combine(Path.GetDirectoryName(CollectionCachePath)!, "discover-installed-v2.json");

    private async Task UpdateCollectionFeedAsync()
    {
        var token = _loadCancellation.Token;
        try
        {
            var files = await DiscoverCatalogFeed.LoadCacheAsync(CollectionCachePath, token);
            _availableCollections = DiscoverCatalogFeed.Parse(files);
            if (ViewModel.ActiveSection == LibrarySection.Discover) await RefreshPackagesAsync();
            var updated = await DiscoverCatalogFeed.RefreshAsync(files, CollectionCachePath, token);
            _usingOfflineCatalog = false;
            if (!ReferenceEquals(updated, files))
            {
                _availableCollections = DiscoverCatalogFeed.Parse(updated);
                if (ViewModel.ActiveSection == LibrarySection.Discover) await RefreshPackagesAsync();
            }
            else if (!_checkingPackages && PackageListStatus?.Text == Strings["OfflineCollectionCatalog"])
                SetPackageListStatus("");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Discover catalog: {0}", ex.Message);
            _usingOfflineCatalog = true;
            if (PackageListStatus is not null) SetPackageListStatus(Strings["OfflineCollectionCatalog"]);
        }
    }

    private bool _checkingPackages;
    private bool _repeatPackageCheck;
    private int _archiveRefreshQueued;

    private void QueueArchiveRefresh()
    {
        if (Interlocked.Exchange(ref _archiveRefreshQueued, 1) != 0) return;
        DispatcherQueue.TryEnqueue(async () =>
        {
            try { await Task.Delay(350, _loadCancellation.Token); }
            catch (OperationCanceledException) { return; }
            finally { Interlocked.Exchange(ref _archiveRefreshQueued, 0); }
            if (ViewModel.ActiveSection == LibrarySection.Discover) await RefreshPackagesAsync();
        });
    }

    private void SetPackageListStatus(string text)
    {
        PackageListStatus.Text = text;
        PackageListStatus.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void RefreshPackages_Click(object sender, RoutedEventArgs args)
    {
        _checkedArchiveRevision = null;
        if (_collectionFeedTask is null || _collectionFeedTask.IsCompleted)
            _collectionFeedTask = UpdateCollectionFeedAsync();
        else
            await RefreshPackagesAsync();
        await _collectionFeedTask;
    }

    private void PackageSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ImportRepositoryPackage is not null)
            ImportRepositoryPackage.IsEnabled = !_isImporting && PackageSelector.SelectedItem is RepositoryPackageOption;
    }

    private RepositoryPackageOption CreatePackageOption(DiscoverCollection package)
    {
        var artwork = ViewModel.LoadCollectionArtwork(package.Name, 160) ?? LibraryGroup.CollectionPlaceholder;
        return new(package, package.Name, artwork);
    }

    private void PackageArtwork_ImageFailed(object sender, ExceptionRoutedEventArgs args) =>
        ((ArtworkViewport)sender).ShowFallback(LibraryGroup.CollectionPlaceholder.UriSource);

    private async Task LoadPackageCoverAsync(RepositoryPackageOption row, CancellationToken token)
    {
        try
        {
            var bytes = await DiscoverCatalogFeed.ReadCoverAsync(row.Package, CollectionCoverCache, token);
            if (bytes is null) return;
            using var stream = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
            var image = new BitmapImage { DecodePixelWidth = 160 };
            await image.SetSourceAsync(stream);
            if (!token.IsCancellationRequested) row.Artwork = image;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Collection cover: {0}", ex.Message); }
    }

    private async Task RefreshPackagesAsync()
    {
        if (PackageSelector is null) return;
        if (_checkingPackages)
        {
            _repeatPackageCheck = true;
            return;
        }
        var token = _loadCancellation.Token;
        var selected = (PackageSelector.SelectedItem as RepositoryPackageOption)?.Package;
        _checkingPackages = true;
        RefreshPackages.IsEnabled = false;
        try
        {
            var collections = _availableCollections;
            CollectionHeaderSummary.Text = collections.Count == 1 ? Strings["OneCollectionEntry"]
                : _app.Localization.Format("CollectionEntryCount", collections.Count);
            var rows = PackageSelector.ItemsSource as RepositoryPackageOption[];
            var covers = Task.CompletedTask;
            var newRows = !ReferenceEquals(_displayedCollections, collections);
            if (rows is null || newRows)
            {
                rows = collections.Select(CreatePackageOption).ToArray();
                PackageSelector.ItemsSource = rows;
                PackageSelector.SelectedItem = rows.FirstOrDefault(row => row.Package.Id == selected?.Id) ?? rows.FirstOrDefault();
                _displayedCollections = collections;
                covers = Task.WhenAll(rows.Select(row => LoadPackageCoverAsync(row, token)));
            }
            var cachePath = InstalledCachePath;
            if (!_installedCacheLoaded)
            {
                var legacyPath = Path.Combine(Path.GetDirectoryName(cachePath)!, "discover-installed-v1.json");
                await Task.Run(() => _installedPackageFiles.Load(cachePath, legacyPath), token);
                _installedCacheLoaded = true;
            }
            IProgress<int>? progress = null;
            if (_installedPackageFiles.Snapshot is not null)
            {
                if (newRows) ApplyInstalledCounts(rows);
            }
            else
            {
                SetPackageListStatus(Strings["CheckingPackages"]);
                PackageInstallProgress.Value = 0;
                PackageInstallProgress.Visibility = Visibility.Visible;
                progress = new Progress<int>(value => PackageInstallProgress.Value = value);
            }
            var settings = await ViewModel.LoadNativeSettingsAsync(token);
            var root = Path.GetFullPath(Environment.ExpandEnvironmentVariables(settings.GameFileDirectory),
                Path.GetDirectoryName(_app.LibraryFeatures.DatabasePath)!);
            var paths = ViewModel.CatalogItems.Where(item => !item.IsPlaceholder)
                .Select(item => Path.GetFullPath(item.FileName, root)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var sizes = collections.SelectMany(year => year.Entries).Select(entry => entry.Reference.Size).ToHashSet();
            var revision = _archiveChanges.Observe(root, paths);
            if (revision is null || revision != _checkedArchiveRevision || !_checkedSizes.SetEquals(sizes))
            {
                var changedPaths = _archiveChanges.ChangedPaths();
                await Task.Run(() => _installedPackageFiles.Installed(paths.ToArray(), sizes, token, cachePath, progress, collections, changedPaths), token);
                _archiveChanges.Acknowledge(revision);
                _checkedArchiveRevision = revision;
                _checkedSizes = sizes;
                ApplyInstalledCounts(rows);
            }
            else if (!ReferenceEquals(collections, _checkedCollections))
            {
                await Task.Run(() => _installedPackageFiles.UpdateCollections(collections, cachePath, token), token);
                ApplyInstalledCounts(rows);
            }
            _checkedCollections = collections;
            PackageInstallProgress.Visibility = Visibility.Collapsed;
            SetPackageListStatus(_usingOfflineCatalog ? Strings["OfflineCollectionCatalog"] : "");
            await covers;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { SetPackageListStatus(ex.Message); }
        finally
        {
            PackageInstallProgress.Visibility = Visibility.Collapsed;
            _checkingPackages = false;
            RefreshPackages.IsEnabled = true;
        }
        if (_repeatPackageCheck && !token.IsCancellationRequested)
        {
            _repeatPackageCheck = false;
            await RefreshPackagesAsync();
        }
    }

    private void ApplyInstalledCounts(RepositoryPackageOption[] rows)
    {
        foreach (var row in rows)
        {
            var entries = row.Package.Entries;
            var count = _installedPackageFiles.CountInstalled(row.Package);
            row.Status = _app.Localization.Format("PackageFilesLocal", count, entries.Length);
        }
    }

    private async void ImportRepositoryPackage_Click(object sender, RoutedEventArgs args)
    {
        if (_isImporting || PackageSelector.SelectedItem is not RepositoryPackageOption { Package: var package }) return;
        _isImporting = true;
        ImportRepositoryPackage.IsEnabled = false;
        var temp = Path.Combine(Path.GetTempPath(), $"DoomLauncher667-{Guid.NewGuid():N}.dl667pack");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        try
        {
            await DiscoverCatalog.WritePackageAsync(package, temp, CollectionCoverCache, cancellation.Token);
            await ImportBundleFromPathAsync(temp);
            _checkedArchiveRevision = null;
            await RefreshPackagesAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) { await ShowErrorAsync(Strings["BundleImportFailed"], ex.Message); }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning("Package cleanup: {0}", ex.Message); }
            _isImporting = false;
            ImportRepositoryPackage.IsEnabled = PackageSelector.SelectedIndex >= 0;
        }
    }
}
