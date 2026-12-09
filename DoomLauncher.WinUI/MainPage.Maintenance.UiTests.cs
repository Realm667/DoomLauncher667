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
