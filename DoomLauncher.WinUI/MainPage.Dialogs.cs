using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async void SidebarScreenshotOpen(object? sender, SidebarScreenshotEventArgs screenshot)
    {
        var image = new Image
        {
            Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 1080),
            Height = Math.Min(760, UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height)),
            Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(screenshot.Uri),
            Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(image, screenshot.Title);
        image.ImageFailed += (_, _) => ShowFeedback(Strings["OpenScreenshot"], Strings["ArtworkUnavailable"], InfoBarSeverity.Warning);
        await FeatureDialog(screenshot.Title, image).ShowAsync();
    }

    private async void SidebarScreenshotDelete(object? sender, SidebarScreenshotEventArgs screenshot) =>
        await FeatureActionAsync(async () =>
        {
            var title = Strings["DeleteScreenshot"];
            var confirmation = FeatureDialog(title, new TextBlock
            {
                Text = Strings["DeleteScreenshotConfirm"],
                TextWrapping = TextWrapping.Wrap,
            }, title);
            if (await confirmation.ShowAsync() != ContentDialogResult.Primary)
                return;

            var token = _loadCancellation.Token;
            if (screenshot.IsMapPreview)
            {
                await RemoveSidebarMapPreviewAsync(screenshot, token);
                return;
            }
            var media = await _app.NativeLibraryService.LoadGameMediaAsync(screenshot.GameFileId, token);
            var file = media.Screenshots.FirstOrDefault(item => Path.GetFullPath(item.FullPath)
                .Equals(screenshot.Uri.LocalPath, StringComparison.OrdinalIgnoreCase));
            if (file is null)
            {
                await ViewModel.RefreshAsync(token);
                return;
            }
            await _app.NativeLibraryService.RemoveScreenshotAsync(screenshot.GameFileId, file.FileId, token);
            await ViewModel.RefreshAsync(token);
            SyncSelection();
        });
    private async Task<T> RunProgressDialogAsync<T>(
        string title,
        string status,
        Func<IProgress<double>, Task<T>> operation,
        Func<string>? currentStatus = null,
        CancellationTokenSource? cancellation = null,
        bool showBackupTimeEstimate = false,
        Func<T, string>? outcome = null,
        double progressScale = 1)
    {
        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            MinWidth = 0,
            Foreground = (Brush)Application.Current.Resources[
                "DoomControlAccentBrush"],
        };
        var percentage = new TextBlock
        {
            Text = "0%",
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var statusText = new TextBlock { Text = status, TextWrapping = TextWrapping.Wrap };
        var content = new StackPanel
        {
            Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 480),
            Spacing = 12,
            Children =
            {
                statusText,
                progressBar,
                percentage,
            },
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = EffectiveDialogTheme,
            Title = title,
            Content = content,
            CloseButtonText = cancellation is null ? string.Empty : Strings["Cancel"],
        };
        LauncherActivity? task = null;
        dialog.CloseButtonClick += (_, _) =>
        {
            if (task?.CanCancel != true) return;
            task.Cancel();
            statusText.Text = Strings["UxStopping"];
            dialog.CloseButtonText = string.Empty;
        };
        ApplyDialogTheme(dialog);
        FitDialogToViewport(dialog);

        var completion = new TaskCompletionSource<T>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Closing += (_, args) => args.Cancel = !completion.Task.IsCompleted;
        dialog.Opened += async (_, _) =>
        {
            task = StartActivity(title, status, cancellation);
            var timer = showBackupTimeEstimate ? Stopwatch.StartNew() : null;
            var estimate = showBackupTimeEstimate ? new BackupTimeEstimate() : null;
            void Committing()
            {
                if (!task.Active || cancellation?.IsCancellationRequested == true) return;
                task.BeginCommit();
                dialog.CloseButtonText = string.Empty;
                statusText.Text = Strings["UxCommit"];
            }
            var progress = new OperationProgress<double>(new Progress<double>(value =>
            {
                if (!task.Active || task.Finishing || cancellation?.IsCancellationRequested == true) return;
                var normalized = Math.Clamp(value * progressScale, 0, 100);
                progressBar.Value = normalized;
                percentage.Text = timer is not null && estimate?.Observe(normalized, timer.Elapsed) is { } remaining
                    ? _app.Localization.Format("BackupTimeRemaining", normalized, FormatBackupDuration(remaining))
                    : $"{normalized:0}%";
                if (currentStatus is not null) statusText.Text = currentStatus();
                task.Report(normalized, statusText.Text);
                if (normalized >= 100 && cancellation is not null) Committing();
            }), Committing);
            try
            {
                var result = await operation(progress);
                var state = result switch
                {
                    ModImportSummary { Cancelled: true } or BulkMetadataApplyResult { Cancelled: true } => "Cancelled",
                    ModImportSummary { Failures.Count: > 0 } or BulkMetadataApplyResult { Failed.Count: > 0 }
                        or SetupScanResult { Warnings.Count: > 0 } => "UxIssues",
                    _ => outcome?.Invoke(result) ?? "UxDone",
                };
                task.Finish(state, currentStatus?.Invoke());
                completion.TrySetResult(result);
            }
            catch (Exception exception)
            {
                var cancelled = exception is OperationCanceledException && cancellation?.IsCancellationRequested == true;
                task.Finish(cancelled ? "Cancelled" : "UxFailed", cancelled ? null : exception.Message);
                completion.TrySetException(exception);
            }
            finally
            {
                dialog.Hide();
            }
        };
        await dialog.ShowAsync();
        return await completion.Task;
    }

    private static string FormatBackupDuration(TimeSpan remaining)
    {
        var seconds = Math.Max(1, Math.Ceiling(remaining.TotalSeconds));
        var duration = TimeSpan.FromSeconds(seconds >= 15 ? Math.Ceiling(seconds / 5) * 5 : seconds);
        if (duration.TotalHours >= 1)
            return $"{(int)duration.TotalHours} h {duration.Minutes:00} min";
        return duration.Minutes > 0 ? $"{duration.Minutes} min {duration.Seconds:00} s" : $"{duration.Seconds} s";
    }

    private async Task<ModScanPreflight>
        ResolveIwadsInModsAsync()
    {
        var inspection = await RunProgressDialogAsync(
            Strings["CheckingModsForIwads"],
            Strings["CheckingModsForIwadsStatus"],
            progress => _app.FirstSetupService.InspectModsForIwadsAsync(
                _loadCancellation.Token,
                progress));
        var decisions = new Dictionary<string, IwadInModsAction>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var prompt in inspection.Prompts)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = EffectiveDialogTheme,
                Title = Strings["IwadFoundInModsTitle"],
                Content = new TextBlock
                {
                    MaxWidth = 620,
                    Text = _app.Localization.Format(
                        "IwadFoundInModsMessage",
                        prompt.FileName,
                        string.Join(", ", prompt.DetectedIwads)),
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = Strings["MoveAndRegisterIwad"],
                SecondaryButtonText = Strings["KeepAsMod"],
                DefaultButton = ContentDialogButton.Primary,
            };
            ApplyDialogTheme(dialog);
            var result = await dialog.ShowAsync();
            decisions[Path.GetFullPath(prompt.FilePath)] =
                result == ContentDialogResult.Primary
                    ? IwadInModsAction.MoveAndRegister
                    : IwadInModsAction.KeepAsMod;
        }
        return new(decisions, inspection.UnreadableArchives);
    }

    private async Task ShowActionMessageAsync(
        string title,
        string message,
        string action)
    {
        // Setup/wizard Next and Finish remain explicit. Routine acknowledgments
        // no longer interrupt selection, keyboard focus or navigation.
        if (action == Strings["Close"] || action == Strings["Ok"])
        {
            ShowFeedback(title, message);
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = EffectiveDialogTheme,
            Title = title,
            Content = new ScrollViewer
            {
                MaxHeight = 480,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            },
            PrimaryButtonText = action,
            DefaultButton = ContentDialogButton.Primary,
        };
        ApplyDialogTheme(dialog);
        await dialog.ShowAsync();
    }

    private async Task ShowErrorAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = EffectiveDialogTheme,
            Title = title,
            Content = new StackPanel { Spacing = 12, Children = {
                new TextBlock { Text = Strings["ActionFailedGuidance"], TextWrapping = TextWrapping.Wrap },
                new Expander { Header = Strings["TechnicalDetails"], HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Content = new ScrollViewer { MaxHeight = 300, Content = new TextBlock { Text = message, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap } } }
            } },
            CloseButtonText = Strings["Close"],
        };
        ApplyDialogTheme(dialog);
        await dialog.ShowAsync();
        if (message.Contains(".pending", StringComparison.OrdinalIgnoreCase)) await ShowRecoveryAsync(onlyIfPending: true);
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = EffectiveDialogTheme,
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = Strings["Ok"],
            DefaultButton = ContentDialogButton.Primary,
        };
        ApplyDialogTheme(dialog);
        await dialog.ShowAsync();
    }

    private sealed class ImportConflictBatch
    {
        public ImportFileConflictResolution? Remaining { get; set; }
    }

    private async Task<ImportFileConflictResolution> AskImportConflictResolutionAsync(
        string fileName, ImportConflictBatch? batch = null, bool offerApplyToRemaining = false)
    {
        if (batch?.Remaining is { } remaining) return remaining;
        var message = new TextBlock
        {
            Text = _app.Localization.Format("ImportFileConflictMessage", fileName),
            TextWrapping = TextWrapping.Wrap,
        };
        var applyToRemaining = offerApplyToRemaining ? new CheckBox { Content = Strings["ApplyRemainingConflicts"] } : null;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = EffectiveDialogTheme,
            Title = Strings["ImportFileConflictTitle"],
            Content = applyToRemaining is null ? message : new StackPanel { Spacing = 12, Children = { message, applyToRemaining } },
            PrimaryButtonText = Strings["Overwrite"],
            SecondaryButtonText = batch is null ? "" : Strings["SkipAll"],
            CloseButtonText = Strings["Skip"],
            DefaultButton = ContentDialogButton.Close,
        };
        ApplyDialogTheme(dialog);
        var choice = await dialog.ShowAsync();
        var resolution = choice == ContentDialogResult.Primary
            ? ImportFileConflictResolution.Overwrite
            : ImportFileConflictResolution.Skip;
        if (batch is not null && (choice == ContentDialogResult.Secondary || applyToRemaining?.IsChecked == true))
            batch.Remaining = resolution;
        return resolution;
    }

}
