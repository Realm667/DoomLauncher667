using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private static async Task OpenExistingFolderAsync(string path)
    {
        while (!Directory.Exists(path))
            path = Path.GetDirectoryName(path) ?? throw new DirectoryNotFoundException(path);
        if (!await Windows.System.Launcher.LaunchFolderAsync(await Windows.Storage.StorageFolder.GetFolderFromPathAsync(path)))
            throw new IOException(path);
    }

    private async Task ShowRecoveryAsync(bool onlyIfPending = false)
    {
        try
        {
            var root = GetPortableRoot();
            var index = 0;
            var page = 0;
            const int pageSize = 50;
            while (!_loadCancellation.IsCancellationRequested)
            {
                var reports = await Task.Run(() => RecoveryLog.Read(root));
                if (reports.Count == 0)
                {
                    if (!onlyIfPending) await ShowActionMessageAsync(Strings["UxRecovery"], Strings["UxEmpty"], Strings["Close"]);
                    return;
                }
                index = Math.Min(index, reports.Count - 1);
                var report = reports[index];
                var count = Math.Max(1, (report.Steps.Count + pageSize - 1) / pageSize);
                page = Math.Min(page, count - 1);
                var entries = await Task.Run(() => report.Steps.Skip(page * pageSize).Take(pageSize).Select(step =>
                {
                    var managed = step.Stage != "batch" && RecoveryLog.Managed(root, step.Path);
                    var exists = managed && Path.Exists(step.Path);
                    var backup = managed && RecoveryLog.HasBackup(root, step);
                    var locked = (exists && RecoveryLog.InUse(step.Path)) || (backup && RecoveryLog.InUse(step.Backup!));
                    return (step, managed, exists, backup, locked,
                        restore: !report.Incomplete && !report.Committed && backup && !locked && RecoveryLog.CanRestore(root, step));
                }).ToArray());
                var body = new StackPanel { Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 540), Spacing = 10 };
                void Line(string value) => body.Children.Add(new TextBlock
                    { Text = value, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap });
                var operation = report.Operation is "ImportBatchTitle" or "UxMigration" or "UxUpdate" or "UxSaves" or "Generate" or "Media"
                    ? Strings[report.Operation] : Strings["UxRecovery"];
                Line($"{operation} · {index + 1}/{reports.Count} · {page + 1}/{count}");
                Line(report.FileName);
                Line(Strings[report.Incomplete ? "UxBroken" : report.Committed ? "UxCommitted" : "UxSafe"]);
                var dialog = FeatureDialog(Strings["UxRecovery"], new ScrollViewer
                    { MaxHeight = UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height), Content = body }, Strings["UxCheck"]);
                dialog.CloseButtonText = Strings["UxLater"];
                dialog.SecondaryButtonText = Strings["UxReviewed"];
                bool next = false;
                RecoveryStep? selected = null;
                if (count > 1 || reports.Count > 1)
                {
                    var more = new Button { Content = Strings["Next"] };
                    more.Click += (_, _) => { next = true; dialog.Hide(); };
                    body.Children.Add(more);
                }
                foreach (var entry in entries)
                {
                    var step = entry.step;
                    Line($"{Strings[step.Stage == "batch" ? "UxAttempt" : !entry.managed ? "UxManual" : entry.exists ? "UxConflict" : "UxAbsent"]}\n{step.Path}");
                    if (step.Backup is { } copy)
                        Line($"{Strings[!entry.managed ? "UxManual" : entry.backup ? "UxBackup" : "UxLost"]}\n{copy}");
                    if (entry.locked) Line(Strings["UxLocked"]);
                    if (entry.managed || step.Path.Equals(Path.Combine(root, "DoomLauncher.sqlite"), StringComparison.OrdinalIgnoreCase))
                    {
                        var open = new Button { Content = Strings["OpenFolder"] };
                        open.Click += async (_, _) =>
                        {
                            try { await OpenExistingFolderAsync(Path.GetDirectoryName(step.Path)!); }
                            catch (Exception e) { open.Content = e.Message; }
                        };
                        body.Children.Add(open);
                    }
                    if (entry.restore)
                    {
                        var restore = new Button { Content = Strings["UxRecover"] };
                        restore.Click += (_, _) => { selected = step; dialog.Hide(); };
                        body.Children.Add(restore);
                    }
                }
                var answer = await dialog.ShowAsync();
                if (next)
                {
                    if (++page == count) { page = 0; index = (index + 1) % reports.Count; }
                }
                else if (selected is not null)
                {
                    var confirm = FeatureDialog(Strings["UxRecover"], new TextBlock { TextWrapping = TextWrapping.Wrap,
                        Text = $"{selected.Backup}\n→ {selected.Path}" }, Strings["UxRecover"]);
                    if (await confirm.ShowAsync() == ContentDialogResult.Primary)
                        await Task.Run(() => RecoveryLog.RestoreMissing(root, selected));
                }
                else if (answer == ContentDialogResult.Secondary)
                {
                    RecoveryLog.Acknowledge(report);
                    page = 0;
                    onlyIfPending = true;
                }
                else if (answer != ContentDialogResult.Primary) return;
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("Recovery: {0}", e.Message);
            await ShowActionMessageAsync(Strings["UxRecovery"], e.Message, Strings["Close"]);
        }
    }
}
