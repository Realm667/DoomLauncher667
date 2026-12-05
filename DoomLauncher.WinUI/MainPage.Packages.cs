using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Net.Http;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private readonly GitHubPackages _packageRepository = new();
    private List<RepositoryPackage>? _publishedPackages;
    private DateTime _packageListTime;
    private bool _checkingPackages;
    private bool _repeatPackageCheck;

    private async void RefreshPackages_Click(object sender, RoutedEventArgs args) => await RefreshPackagesAsync(force: true);

    private void PackageSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ImportRepositoryPackage is not null)
            ImportRepositoryPackage.IsEnabled = !_isImporting && PackageSelector.SelectedItem is RepositoryPackageOption;
    }

    private RepositoryPackageOption CreatePackageOption(RepositoryPackage package)
    {
        var title = Path.GetFileNameWithoutExtension(package.Name);
        var collectionTitle = title.Replace('-', ' ').Replace('_', ' ');
        var localArtwork = ViewModel.CollectionGroups.FirstOrDefault(group =>
            group.Title.Equals(title, StringComparison.OrdinalIgnoreCase) ||
            group.Title.Equals(collectionTitle, StringComparison.OrdinalIgnoreCase))?.CustomArtwork;
        var artwork = package.ArtworkUrl is { } cover
            ? new BitmapImage { UriSource = cover, DecodePixelWidth = 160 }
            : localArtwork ?? LibraryGroup.CollectionPlaceholder;
        return new(package, title, artwork);
    }

    private void PackageArtwork_ImageFailed(object sender, ExceptionRoutedEventArgs args) =>
        ((ArtworkViewport)sender).ShowFallback(LibraryGroup.CollectionPlaceholder.UriSource);

    private async Task RefreshPackagesAsync(bool force = false)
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
        PackageListStatus.Text = Strings["CheckingPackages"];
        try
        {
            if (force || _publishedPackages is null || DateTime.UtcNow - _packageListTime > TimeSpan.FromMinutes(10))
            {
                _publishedPackages = await _packageRepository.ListAsync(token);
                _packageListTime = DateTime.UtcNow;
            }
            var rows = _publishedPackages.Select(CreatePackageOption).ToArray();
            PackageSelector.ItemsSource = rows;
            PackageSelector.SelectedItem = rows.FirstOrDefault(row => row.Package.Name == selected?.Name) ?? rows.FirstOrDefault();
            var membership = new Dictionary<RepositoryPackage, PackageMember[]>();
            foreach (var package in _publishedPackages)
            {
                try { membership[package] = await _packageRepository.MembersAsync(package, token); }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException || ex is TaskCanceledException && !token.IsCancellationRequested)
                { System.Diagnostics.Trace.TraceWarning("Package inspection: {0}", ex.Message); }
            }
            var settings = await ViewModel.LoadNativeSettingsAsync(token);
            var root = Path.GetFullPath(Environment.ExpandEnvironmentVariables(settings.GameFileDirectory),
                Path.GetDirectoryName(_app.LibraryFeatures.DatabasePath)!);
            var paths = ViewModel.CatalogItems.Where(item => !item.IsPlaceholder)
                .Select(item => Path.Combine(root, item.FileName)).ToArray();
            var sizes = membership.Values.SelectMany(entries => entries).Select(entry => entry.Size).ToHashSet();
            var installed = await Task.Run(() => _packageRepository.Installed(paths, sizes, token), token);
            foreach (var row in rows)
            {
                row.Status = membership.TryGetValue(row.Package, out var members)
                    ? _app.Localization.Format("PackageFilesLocal", members.Count(installed.Contains), members.Length)
                    : Strings["PackageStateUnknown"];
            }
            PackageListStatus.Text = _publishedPackages.Count == 0 ? Strings["PackageListEmpty"] : "Realm667/DoomLauncher667-Packages";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { PackageListStatus.Text = ex.Message; }
        finally
        {
            _checkingPackages = false;
            RefreshPackages.IsEnabled = true;
        }
        if (_repeatPackageCheck && !token.IsCancellationRequested)
        {
            _repeatPackageCheck = false;
            await RefreshPackagesAsync();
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
            await RunProgressDialogAsync(Path.GetFileName(package.Name), Strings["DownloadingArchive"],
                progress => GitHubPackages.DownloadAsync(package, temp, progress, cancellation.Token), cancellation: cancellation);
            await ImportBundleFromPathAsync(temp);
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
