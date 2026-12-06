using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using System.ComponentModel;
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
    private bool _openingRepositoryCollection;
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
        foreach (var previous in args.RemovedItems.OfType<RepositoryPackageOption>())
            previous.PropertyChanged -= SelectedPackage_PropertyChanged;
        foreach (var selected in args.AddedItems.OfType<RepositoryPackageOption>())
            selected.PropertyChanged += SelectedPackage_PropertyChanged;
        UpdateRepositoryPackageAction();
    }

    private void SelectedPackage_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(RepositoryPackageOption.InstalledCount))
            UpdateRepositoryPackageAction();
    }

    private void UpdateRepositoryPackageAction()
    {
        if (RepositoryPackageAction is null) return;
        var selected = PackageSelector.SelectedItem as RepositoryPackageOption;
        RepositoryPackageAction.Content = Strings[selected switch
        {
            { IsFullyInstalled: true } => "ShowInLibrary",
            { InstalledCount: > 0 } => "InstallMissingCollectionMods",
            _ => "ImportAction",
        }];
        RepositoryPackageAction.IsEnabled = selected is not null && !_isImporting && !_openingRepositoryCollection;
    }

    private async Task<(string Root, (string Path, int GameFileId, int? IdGamesId)[] Archives)> LoadPackageLibraryArchivesAsync(CancellationToken token)
    {
        var settings = await ViewModel.LoadNativeSettingsAsync(token);
        var root = Path.GetFullPath(Environment.ExpandEnvironmentVariables(settings.GameFileDirectory),
            Path.GetDirectoryName(_app.LibraryFeatures.DatabasePath)!);
        var archives = ViewModel.CatalogItems.Where(item => !item.IsPlaceholder)
            .Select(item => (Path.GetFullPath(item.FileName, root), item.GameFileId, item.IdGamesId)).ToArray();
        return (root, archives);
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
            var (root, archives) = await LoadPackageLibraryArchivesAsync(token);
            var paths = archives.Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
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
            UpdateRepositoryPackageAction();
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
            row.UpdateInstalledCount(_installedPackageFiles.CountInstalled(row.Package), _app.Localization);
    }

    private async void RepositoryPackageAction_Click(object sender, RoutedEventArgs args) =>
        await ActivateRepositoryPackageAsync();

    private async Task ActivateRepositoryPackageAsync()
    {
        if (_isImporting || _openingRepositoryCollection || PackageSelector.SelectedItem is not RepositoryPackageOption selected)
            return;
        if (selected.IsFullyInstalled)
            await OpenInstalledRepositoryCollectionAsync(selected.Package);
        else
            await ImportRepositoryPackageAsync(selected);
    }

    private async Task OpenInstalledRepositoryCollectionAsync(DiscoverCollection package, IReadOnlySet<int>? installedIds = null)
    {
        _openingRepositoryCollection = true;
        UpdateRepositoryPackageAction();
        var token = _loadCancellation.Token;
        var name = DatabaseTextSanitizer.SingleLine(package.Name);
        LibraryGroup? FindGroup() => ViewModel.CollectionGroups.FirstOrDefault(group =>
            string.Equals(group.Title, name, StringComparison.OrdinalIgnoreCase));
        try
        {
            var group = FindGroup();
            if (group is null)
            {
                var ids = installedIds;
                if (ids is null)
                {
                    var (_, archives) = await LoadPackageLibraryArchivesAsync(token);
                    var changedPaths = _archiveChanges.ChangedPaths();
                    ids = await Task.Run(() => _installedPackageFiles.FindInstalledGameIds(package, archives, changedPaths, token), token);
                }
                if (ids is null)
                {
                    _checkedArchiveRevision = null;
                    await RefreshPackagesAsync();
                    throw new InvalidOperationException(Strings["PackageArchivesChanged"]);
                }
                await ViewModel.AddGamesToCollectionAsync(name, ids, token, createOnly: true);
                group = FindGroup() ?? throw new InvalidOperationException(Strings["PackageArchivesChanged"]);
            }

            var previous = ViewModel.ActiveSection;
            if (previous != LibrarySection.Discover) return;
            RememberNavigation(previous, LibrarySection.Collections);
            _sectionScrollOffsets[previous] = SectionScrollViewer(previous)?.VerticalOffset ?? 0;
            ViewModel.SetSection(LibrarySection.Collections);
            RestoreActiveNavigationSelection();
            OpenCollectionGroup(group);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { await ShowErrorAsync(Strings["CollectionUpdateFailed"], ex.Message); }
        finally
        {
            _openingRepositoryCollection = false;
            UpdateRepositoryPackageAction();
        }
    }

    private async Task ImportRepositoryPackageAsync(RepositoryPackageOption selected)
    {
        _isImporting = true;
        UpdateRepositoryPackageAction();
        var temp = Path.Combine(Path.GetTempPath(), $"DoomLauncher667-{Guid.NewGuid():N}.dl667pack");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        try
        {
            var package = selected.Package;
            var token = cancellation.Token;
            var (_, archives) = await LoadPackageLibraryArchivesAsync(token);
            var changedPaths = _archiveChanges.ChangedPaths();
            var plan = await Task.Run(() => _installedPackageFiles.PlanInstall(package, archives, changedPaths, token), token);
            selected.UpdateInstalledCount(package.Entries.Length - plan.Missing.Entries.Length, _app.Localization);
            if (selected.IsFullyInstalled)
            {
                _checkedArchiveRevision = null;
                await OpenInstalledRepositoryCollectionAsync(package, plan.ExistingGameIds);
                return;
            }
            await DiscoverCatalog.WritePackageAsync(plan.Missing, temp, CollectionCoverCache, token);
            await ImportBundleFromPathAsync(temp, plan.ExistingGameIds.Count > 0 ? (package.Name, plan.ExistingGameIds) : null);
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
            UpdateRepositoryPackageAction();
        }
    }
}
