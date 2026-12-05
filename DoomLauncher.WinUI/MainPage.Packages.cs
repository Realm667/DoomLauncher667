using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
            ImportRepositoryPackage.IsEnabled = !_isImporting && PackageSelector.SelectedItem is ComboBoxItem;
    }

    private async Task RefreshPackagesAsync(bool force = false)
    {
        if (PackageSelector is null) return;
        if (_checkingPackages)
        {
            _repeatPackageCheck = true;
            return;
        }
        var token = _loadCancellation.Token;
        var selected = (PackageSelector.SelectedItem as ComboBoxItem)?.Tag as RepositoryPackage;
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
            PackageSelector.Items.Clear();
            var rows = new Dictionary<RepositoryPackage, ComboBoxItem>();
            foreach (var package in _publishedPackages)
            {
                var name = Path.GetFileNameWithoutExtension(package.Name);
                var row = new ComboBoxItem { Tag = package, Content = name };
                rows.Add(package, row);
                PackageSelector.Items.Add(row);
                if (package.Name == selected?.Name) PackageSelector.SelectedItem = row;
            }
            if (PackageSelector.SelectedIndex < 0 && rows.Count > 0) PackageSelector.SelectedIndex = 0;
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
            foreach (var (package, row) in rows)
            {
                var status = membership.TryGetValue(package, out var members)
                    ? _app.Localization.Format("PackageFilesLocal", members.Count(installed.Contains), members.Length)
                    : Strings["PackageStateUnknown"];
                row.Content = $"{Path.GetFileNameWithoutExtension(package.Name)} · {status}";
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
        if (_isImporting || PackageSelector.SelectedItem is not ComboBoxItem { Tag: RepositoryPackage package }) return;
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
