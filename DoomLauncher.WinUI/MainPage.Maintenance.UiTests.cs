using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task CheckMaintenanceAsync(string root, Action<bool, string> check)
    {
        await CheckDuplicateModsAsync(root, check);
        var target = Path.Combine(root, "Data", "interrupted.wad");
        var copy = target + ".rollback-" + Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(copy, "backup");
        using (var pending = new Services.RecoveryLog(root, "UxMigration"))
        {
            pending.Write(new("ready", target, copy, Services.RecoveryLog.Hash(copy)));
            pending.Dispose();
            var preview = ShowRecoveryAsync(onlyIfPending: true);
            for (var attempt = 0; attempt < 200 && _activeThemedDialog is null && !preview.IsCompleted; attempt++)
                await Task.Delay(25);
            var report = _activeThemedDialog ?? throw new InvalidOperationException("No recovery preview");
            check(report.Content is ScrollViewer { Content: StackPanel entries }
                && entries.Children.OfType<TextBlock>().Any(label => label.Text.Contains(copy))
                && entries.Children.OfType<Button>().Any(button => Equals(button.Content, Strings["UxRecover"])),
                "Recovery preview shows a verified backup and an explicit restore action");
            report.Hide();
            await preview.WaitAsync(TimeSpan.FromSeconds(5));
            check(File.Exists(pending.FileName) && File.Exists(copy) && !File.Exists(target),
                "Later preserves the report and makes no repairs");
            pending.Complete();
        }
        File.Delete(copy);
        using var cancellable = new CancellationTokenSource();
        var operation = StartActivity("Check", "Working", cancellable);
        operation.Report(25, "Working");
        check(TaskCountBadge.Value == 1 && operation.CanCancel, "Task status exposes running work");
        var signal = new Services.OperationProgress<double>(new Progress<double>(), operation.BeginCommit);
        await Task.Run(() => Services.OperationProgress<double>.BeforeCommitAsync(signal, cancellable.Token));
        operation.Cancel();
        check(!operation.CanCancel && !operation.Stop.IsEnabled && !cancellable.IsCancellationRequested,
            "Commit phase disables cancellation");
        operation.Finish("UxDone");
        var other = StartActivity("Check", "Working", cancellable);
        other.Cancel();
        other.Finish("Cancelled");
        check(cancellable.IsCancellationRequested && TaskCountBadge.Visibility == Visibility.Collapsed,
            "Cancellation reaches only an active task and clears its badge");

        var measured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var backup = RunProgressDialogAsync(Strings["CreateBackup"], Strings["MaintenanceDescription"], async progress =>
        {
            progress.Report(2);
            await measured.Task;
            await Task.Delay(TimeSpan.FromSeconds(2.2));
            progress.Report(4);
            return await finish.Task;
        }, showBackupTimeEstimate: true);
        try
        {
            var initial = await WaitForDialogContentAsync<TextBlock>(text => text.Text == "2%");
            measured.TrySetResult();
            var estimate = await WaitForDialogContentAsync<TextBlock>(text => text.Text.StartsWith("4% · ", StringComparison.Ordinal));
            check(ReferenceEquals(initial, estimate) && estimate.Text.Contains("min", StringComparison.Ordinal),
                "The backup dialog adds an approximate time after measuring progress");
        }
        finally
        {
            measured.TrySetResult();
            finish.TrySetResult(true);
            await backup.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private async Task CheckDuplicateModsAsync(string root, Action<bool, string> check)
    {
        var settings = await ViewModel.LoadNativeSettingsAsync();
        var mods = Path.GetFullPath(Path.Combine(root, settings.GameFileDirectory, "Mods"));
        check(!Path.IsPathFullyQualified(settings.GameFileDirectory) && Directory.Exists(mods)
            && !Directory.Exists(Path.Combine(Environment.CurrentDirectory, settings.GameFileDirectory, "Mods")),
            "The duplicate-scan fixture uses relative Data settings and starts outside the portable root");

        var id = Guid.NewGuid().ToString("N");
        var original = Path.Combine(mods, $"duplicate-test-{id}.wad");
        var duplicate = Path.Combine(mods, $"duplicate-copy-{id}.wad");
        await File.WriteAllTextAsync(original, id);
        File.Copy(original, duplicate);
        try
        {
            var workflow = ShowMaintenanceDialogAsync();
            var menu = await WaitForDialogContentAsync<Button>(button => Equals(button.Content, Strings["FindDuplicates"]));
            ((IInvokeProvider)new ButtonAutomationPeer(menu).GetPattern(PatternInterface.Invoke)).Invoke();
            var list = await WaitForDialogContentAsync<ListView>();
            var matches = list.Items.OfType<DuplicateRow>().Select(row => row.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            check(matches.Contains(original) && matches.Contains(duplicate) && File.Exists(original) && File.Exists(duplicate),
                "Find duplicate mod files resolves the portable Mods folder and shows both matching files");
            _activeThemedDialog!.Hide();
            await workflow.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            File.Delete(original);
            File.Delete(duplicate);
        }
    }

    private async Task<T> WaitForDialogContentAsync<T>(Func<T, bool>? matches = null) where T : FrameworkElement
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (_activeThemedDialog is { Content: StackPanel panel }
                && panel.Children.OfType<T>().FirstOrDefault(control => matches is null || matches(control)) is { } match)
                return match;
            await Task.Delay(25);
        }
        throw new InvalidOperationException($"The maintenance dialog did not show the expected {typeof(T).Name}.");
    }
}
