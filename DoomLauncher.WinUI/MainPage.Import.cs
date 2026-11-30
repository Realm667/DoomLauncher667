using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Net.Http;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private static readonly HttpClient ArchiveDownloadClient = new(new HttpClientHandler { UseCookies = false });
    private bool _isImporting;

    private async void ImportUrlButton_Click(object sender, RoutedEventArgs args)
    {
        if (_isImporting) return;
        var url = new TextBox { Name = "ArchiveUrlInput", Header = Strings["ArchiveUrl"], PlaceholderText = "https://…",
            InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Url) } } };
        var error = new TextBlock { Text = Strings["ArchiveUrlInvalid"], TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var dialog = FeatureDialog(Strings["ImportFromUrl"], new StackPanel { Width = 480, Spacing = 8, Children = { url, error } }, Strings["ImportAction"]);
        Uri? uri = null;
        dialog.PrimaryButtonClick += (_, click) =>
        {
            click.Cancel = !Uri.TryCreate(url.Text.Trim(), UriKind.Absolute, out uri) || !UrlArchiveDownload.IsHttpUrl(uri);
            error.Visibility = click.Cancel ? Visibility.Visible : Visibility.Collapsed;
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || uri is null) return;

        var staging = Path.Combine(Path.GetTempPath(), "DoomLauncher-UrlImport-" + Guid.NewGuid().ToString("N"));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        _isImporting = true;
        try
        {
            var mirror = UrlArchiveDownload.TryGetIdGamesPath(uri) is null ? null
                : await _app.IdGamesService.GetMirrorAsync(cancellation.Token);
            var path = await RunProgressDialogAsync(Strings["ImportFromUrl"], Strings["DownloadingArchive"],
                progress => UrlArchiveDownload.DownloadAsync(ArchiveDownloadClient, uri, staging, progress, cancellation.Token, mirror), cancellation: cancellation);
            if (path is null)
            {
                await ShowErrorAsync(Strings["ImportFromUrl"], Strings["ArchiveUrlDirectLinkRequired"]);
                return;
            }
            _isImporting = false;
            await ImportModPathsAsync([path]);
        }
        catch (BrowserArchiveDownloadRequiredException required)
        {
            _isImporting = false;
            try { await ImportProtectedAttachmentAsync(required.Url); }
            catch (Exception fallbackError) { await ShowErrorAsync(Strings["ImportFromUrl"], fallbackError.Message); }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception) { await ShowErrorAsync(Strings["ImportFromUrl"], exception.Message); }
        finally
        {
            _isImporting = false;
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning("URL import cleanup: {0}", exception.Message); }
        }
    }

    private async Task ImportProtectedAttachmentAsync(Uri url)
    {
        var title = Strings["ImportFromUrl"];
        var browser = FeatureDialog(title, new TextBlock { Text = Strings["ArchiveUrlBrowserRequired"], TextWrapping = TextWrapping.Wrap },
            Strings["ArchiveUrlOpenBrowser"]);
        if (await browser.ShowAsync() != ContentDialogResult.Primary) return;
        if (!await Windows.System.Launcher.LaunchUriAsync(url))
        {
            await ShowErrorAsync(title, Strings["ArchiveUrlBrowserRequired"]);
            return;
        }
        var download = FeatureDialog(title, new TextBlock { Text = Strings["ArchiveUrlPickAfterDownload"], TextWrapping = TextWrapping.Wrap },
            Strings["ArchiveUrlPickFile"]);
        if (await download.ShowAsync() == ContentDialogResult.Primary)
            await ImportModPathsAsync(await PickModFilesAsync());
    }

    private async Task ImportModPathsAsync(IReadOnlyList<string> paths)
    {
        if (_isImporting || paths.Count == 0) return;
        _isImporting = true;
        try
        {
            var requests = new List<ModImportRequest>();
            ImportFileConflictResolution? remainingResolution = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                var name = Path.GetFileName(path);
                var importingIwads = ViewModel.CurrentCategoryFilter == ViewModels.LibraryCategoryFilter.Iwads;
                var conflict = importingIwads ? null : await ViewModel.FindImportConflictAsync(name, _loadCancellation.Token);
                var resolution = ImportFileConflictResolution.Fail;
                if (!importingIwads && (conflict is not null || !seen.Add(name)))
                {
                    if (remainingResolution.HasValue) resolution = remainingResolution.Value;
                    else
                    {
                        var all = new CheckBox { Content = Strings["ApplyRemainingConflicts"] };
                        var dialog = new ContentDialog
                        {
                            XamlRoot = XamlRoot, Title = Strings["ImportFileConflictTitle"],
                            Content = new StackPanel { Spacing = 12, Children = {
                                new TextBlock { Text = _app.Localization.Format("ImportFileConflictMessage", name), TextWrapping = TextWrapping.Wrap }, all } },
                            PrimaryButtonText = Strings["Overwrite"], CloseButtonText = Strings["Skip"],
                            DefaultButton = ContentDialogButton.Close,
                        };
                        ApplyDialogTheme(dialog);
                        resolution = await dialog.ShowAsync() == ContentDialogResult.Primary
                            ? ImportFileConflictResolution.Overwrite : ImportFileConflictResolution.Skip;
                        if (all.IsChecked == true) remainingResolution = resolution;
                    }
                }
                requests.Add(new(path, resolution));
            }
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
            var status = string.Empty;
            var result = await RunProgressDialogAsync(Strings["ImportBatchTitle"], Strings["ImportBatchPreparing"], progress =>
                ViewModel.ImportFilesAsync(requests, new Progress<ModImportProgress>(update =>
                {
                    status = $"{update.Completed + (update.Completed < update.Total ? 1 : 0)} / {update.Total} · {update.FileName}";
                    progress.Report(update.Total == 0 ? 100 : 100d * update.Completed / update.Total);
                }), cancellation.Token), () => status, cancellation);
            SyncSelection();
            var message = _app.Localization.Format("ImportBatchSummary", result.Imported, result.Updated, result.Skipped, result.Failures.Count);
            if (result.Cancelled) message += Environment.NewLine + Strings["ImportBatchCancelled"];
            foreach (var failure in result.Failures)
                message += $"{Environment.NewLine}• {failure.FileName}: {failure.Message}";
            if (result.Cancelled || !await OfferMapPreviewsAsync(result.NewModIds, message))
                await ShowActionMessageAsync(Strings["ImportBatchTitle"], message, Strings["Close"]);
        }
        catch (OperationCanceledException) when (_loadCancellation.IsCancellationRequested) { }
        catch (Exception error) { await ShowErrorAsync(Strings["ImportBatchTitle"], error.Message); }
        finally { _isImporting = false; }
    }
}
