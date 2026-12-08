using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Win32.SafeHandles;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private Task? _firstSetupAcceptance;
    private readonly List<string> _firstSetupActions=[];

    private void StartFirstSetupAcceptance()
    {
        if(!Environment.GetCommandLineArgs().Contains("--release-acceptance"))return;
        var root=Environment.GetEnvironmentVariable("DOOMLAUNCHER_UI_TEST_ROOT");
        if(root is null || !File.Exists(Path.Combine(root,".first-setup-test")))return;
        if(!File.Exists(Path.Combine(root,".release-test-instance")) || !Path.GetFullPath(root).TrimEnd('\\').Equals(Path.GetFullPath(GetPortableRoot()).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("First-setup acceptance requires a marked isolated installation.");
        _firstSetupAcceptance=DriveFirstSetupAsync(root);
    }

    private async Task DriveFirstSetupAsync(string root)
    {
        var handled=new HashSet<ContentDialog>();var watch=Stopwatch.StartNew();
        try
        {
            var gameFormatsExplained = false;
            while(watch.Elapsed.TotalSeconds<120)
            {
                await Task.Delay(50);
                var dialog=_activeThemedDialog;
                if(dialog is null || handled.Contains(dialog))continue;
                string? buttonName=null;string? action=null;
                if(dialog.PrimaryButtonText==Strings["Migrate"] && dialog.CloseButtonText==Strings["Skip"]){buttonName="CloseButton";action=Strings["Skip"];}
                else if(new[]{Strings["StartSetup"],Strings["ScanAndContinue"],Strings["Next"],Strings["Finish"]}.Contains(dialog.PrimaryButtonText))
                {buttonName="PrimaryButton";action=dialog.PrimaryButtonText;}
                else if(!string.IsNullOrEmpty(dialog.PrimaryButtonText)||!string.IsNullOrEmpty(dialog.CloseButtonText))
                    throw new InvalidOperationException("Unexpected setup dialog buttons: "+dialog.PrimaryButtonText+" / "+dialog.CloseButtonText);
                if(buttonName is null)continue;
                dialog.UpdateLayout();
                if (VisualDescendants<TextBlock>(dialog).Any(text => text.Text == Strings["FirstSetupIwadsHelp"]
                    && text.Text.Contains("IWAD", StringComparison.Ordinal) && text.Text.Contains("IPK3", StringComparison.Ordinal)))
                    gameFormatsExplained = true;
                var button=VisualDescendants<Button>(dialog).SingleOrDefault(b=>b.Name==buttonName && b.IsEnabled);
                if(button is null)continue;
                handled.Add(dialog);_firstSetupActions.Add(action!);
                ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                if(action==Strings["Finish"])
                {
                    if (!gameFormatsExplained) throw new InvalidOperationException("First setup did not explain IWAD and IPK3 game files.");
                    return;
                }
            }
            throw new TimeoutException("First-setup dialogs did not finish.");
        }
        catch(Exception error)
        {
            await File.WriteAllTextAsync(Path.Combine(root,"release-test-report.json"),JsonSerializer.Serialize(new{Passed=false,Checks=_firstSetupActions,Error=error.ToString()}));
            _app.MainWindow!.Close();
        }
    }

    private async Task CheckExternalDefinitionSaveAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        var originalDefault = (await _app.NativeLibraryService.LoadSettingsAsync()).DefaultSourcePortId;
        var external = Path.Combine(Path.GetTempPath(), "DL667-external-port-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(external);
        await File.WriteAllTextAsync(Path.Combine(external, "fixture.exe"), "Synthetic fixture; never executed.");
        var showing = ShowLauncherDefinitionsDialogAsync();
        ContentDialog? dialog = null;
        try
        {
            for (var attempt=0; attempt<200 && _activeThemedDialog is null && !showing.IsCompleted; attempt++) await Task.Delay(50);
            if (showing.IsFaulted) await showing;
            dialog = _activeThemedDialog ?? throw new InvalidOperationException("Definition dialog did not open.");
            await layout();
            check(VisualDescendants<ToggleButton>(dialog).Any(tab => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(tab) == "Game")
                && VisualDescendants<TextBlock>(dialog).Any(text => text.Text == Strings["DefinitionsIntro"]
                    && text.Text.Contains("IWAD", StringComparison.Ordinal) && text.Text.Contains("IPK3", StringComparison.Ordinal)),
                "Setup labels the game tab Game and explains the required IWAD or IPK3 file");
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "setup-game-formats.png"), 1, dialog);
            T Control<T>(string name) where T: FrameworkElement => VisualDescendants<T>(dialog).Single(c => c.Name == name);
            var choices=Control<ListView>("DefinitionSourcePortChoice"); choices.SelectedIndex=0;
            var name=Control<TextBox>("DefinitionSourcePortName");
            var version=Control<TextBox>("DefinitionSourcePortVersion");
            Control<TextBox>("DefinitionSourcePortDirectory").Text=external;
            Control<TextBox>("DefinitionSourcePortExecutable").Text=Path.Combine(external,"fixture.exe");
            Control<CheckBox>("DefinitionSourcePortDefault").IsChecked = true;
            var save=Control<Button>("DefinitionSaveButton");
            var status=Control<InfoBar>("DefinitionSaveStatus");
            foreach (var revision in new[] { "1.2", "2.0" })
            {
                name.Text="ZZZ External regression " + revision; version.Text=revision; status.IsOpen=false;
                ((IInvokeProvider)new ButtonAutomationPeer(save).GetPattern(PatternInterface.Invoke)).Invoke();
                for(var attempt=0;attempt<200 && (!status.IsOpen || !save.IsEnabled);attempt++) await Task.Delay(50);
                await layout();
                check(status.IsOpen && status.Severity==InfoBarSeverity.Success && ReferenceEquals(_activeThemedDialog,dialog),
                    "External source-port create/rename saves inside the existing dialog: " + revision + " / " + status.Message);
                var saved=(await _app.NativeLibraryService.LoadLauncherDefinitionsAsync()).SourcePorts.Single(p=>p.Name==name.Text);
                check(saved.Version==revision && Path.GetFullPath(saved.Directory)==external,
                    "External source-port name, version and directory persist: " + revision);
                check((await _app.NativeLibraryService.LoadSettingsAsync()).DefaultSourcePortId == saved.SourcePortId,
                    "Setup's default source port checkbox changes the effective launch setting");
            }
            check(Control<InfoBar>("DefinitionPortableWarning").IsOpen,
                "External references retain an inline portability warning, without a nested ContentDialog");
        }
        finally
        {
            dialog?.Hide(); await showing;
            var settings = await _app.NativeLibraryService.LoadSettingsAsync();
            await _app.NativeLibraryService.UpdateSettingsAsync(settings with { DefaultSourcePortId = originalDefault });
            File.Delete(Path.Combine(external,"fixture.exe")); Directory.Delete(external);
        }
    }

    // A separate opt-in mode allows upgrade and large-migration tests to use
    // their own databases, never a user's running installation.
    private async Task RunReleaseAcceptanceAsync()
    {
        var args=Environment.GetCommandLineArgs();
        if(!args.Contains("--release-acceptance")) return;
        var root=Environment.GetEnvironmentVariable("DOOMLAUNCHER_UI_TEST_ROOT");
        if(root is null || !File.Exists(Path.Combine(root,".release-test-instance"))
            || !Path.GetFullPath(root).TrimEnd('\\').Equals(Path.GetFullPath(GetPortableRoot()).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Release acceptance requires a marked isolated installation.");
        var checks=new List<string>();string? failure=null;
        void Check(bool condition,string text) { if(!condition)throw new InvalidOperationException(text);checks.Add(text); }
        async Task Layout() { await Task.Delay(50);UpdateLayout();await Task.Delay(50); }
        try
        {
            Check(!ViewModel.HasError,"Portable installation starts and loads its catalog without errors");
            if(File.Exists(Path.Combine(root,".first-setup-test")))
            {
                Check(_firstSetupActions.Count(a=>a==Strings["ScanAndContinue"])==4,"Fresh installation completes all four real setup scans");
                Check(_firstSetupActions.Count(a=>a==Strings["Next"])==4 && _firstSetupActions.Contains(Strings["Finish"]),"Fresh setup scan results use Next and final completion uses Finish");
                Check(!await _app.FirstSetupService.ShouldRunWizardAsync(),"Completed first setup is persisted and will not repeat on restart");
            }
            // Keep upgrade fixtures read-only: source-port editing is covered by
            // the separate native smoke fixture, not mixed with preservation checks.
            var expectedPath=Path.Combine(root,"expected-entry-count.txt");
            if(File.Exists(expectedPath))
            {
                var expected=int.Parse(await File.ReadAllTextAsync(expectedPath));
                Check(ViewModel.CatalogItems.Count==expected,"All " + expected + " migrated library entries load");
                ShellNavigation.SelectedItem=ShellNavigation.MenuItems.OfType<NavigationViewItem>().Single(i=>i.Tag?.ToString()=="Collections");
                ViewModel.SetSection(LibrarySection.Collections);_showCollectionList=true;UpdateCollectionsViewControls();await Layout();
                Check(ViewModel.CollectionGroups.Sum(g=>g.Items.Count)==expected,"Collection memberships survive large-library migration");
                var rows=VisualDescendants<ListView>(CollectionListHost).Where(l=>l.Items.Count>100).ToArray();
                Check(rows.Length>0,"Migrated accordion collection rows are rendered");
                foreach(var list in rows)
                {
                    var realized=Enumerable.Range(0,list.Items.Count).Count(i=>list.ContainerFromIndex(i) is not null);
                    Check(list.ActualHeight<=560 && realized<200,"Collection accordion recycles rows: " + realized + "/"+list.Items.Count);
                    list.ScrollIntoView(list.Items[list.Items.Count-1]);await Layout();
                    Check(list.ContainerFromIndex(list.Items.Count-1) is not null,"Last accordion mod remains reachable without realizing the whole collection");
                }
                var lastCollectionIndex = ViewModel.CollectionGroups.Count - 1;
                for (var pass = 0; pass < 3; pass++)
                {
                    for (var attempt = 0; attempt < 8 && CollectionAccordionRepeater.TryGetElement(lastCollectionIndex) is null; attempt++)
                    {
                        CollectionListHost.ChangeView(null, CollectionListHost.ScrollableHeight, null, true);
                        await Layout();
                    }

                    Check(CollectionAccordionRepeater.TryGetElement(lastCollectionIndex) is Border,
                        "Scrolling the accordion reaches the last collection without a native container failure");
                    CollectionListHost.ChangeView(null, 0, null, true);
                    await Layout();
                    Check(CollectionAccordionRepeater.TryGetElement(0) is Border
                        && CollectionAccordionRepeater.TryGetElement(lastCollectionIndex) is null,
                        "Returning to the top recycles distant collection cards");
                }
                var group=ViewModel.CollectionGroups.OrderByDescending(g=>g.Items.Count).First();
                OpenCollectionGroup(group);_showCollectionDetailList=true;UpdateCollectionsViewControls();await Layout();
                var detailRealized=Enumerable.Range(0,group.Items.Count).Count(i=>CollectionDetailGameList.ContainerFromIndex(i) is not null);
                Check(detailRealized>0 && detailRealized<200,"Collection detail table also recycles rows: "+detailRealized+"/"+group.Items.Count);
                CollectionDetailGameList.ScrollIntoView(group.Items[^1]);await Layout();
                Check(CollectionDetailGameList.ContainerFromIndex(group.Items.Count-1) is not null,"Last detail-table mod is reachable");
                _showCollectionDetailList=false;UpdateCollectionsViewControls();await Layout();
                CollectionDetailGameGrid.ScrollIntoView(group.Items[^1]);await Layout();
                Check(CollectionDetailGameGrid.ContainerFromIndex(group.Items.Count-1) is not null,"Large collection tile view reaches its last mod");
                CollectionBackButton_Click(this,new RoutedEventArgs());_showCollectionList=false;UpdateCollectionsViewControls();await Layout();
                Check(CollectionOverviewHost.Visibility==Visibility.Visible,"Collection overview remains usable after repeated table/tile navigation");

                var pickerTask = ShowAddModsToCollectionDialogAsync(group);
                for (var attempt = 0; attempt < 100 && _activeThemedDialog is null && !pickerTask.IsCompleted; attempt++)
                    await Task.Delay(50);
                if (pickerTask.IsFaulted)
                    await pickerTask;
                var picker = _activeThemedDialog ?? throw new InvalidOperationException("The migrated collection picker did not open.");
                try
                {
                    await Layout();
                    var candidates = VisualDescendants<ListView>(picker).Single(list => list.Name == "CollectionAddCandidates");
                    var realized = Enumerable.Range(0, candidates.Items.Count).Count(index => candidates.ContainerFromIndex(index) is not null);
                    Check(candidates.Items.Count == expected - group.Items.Count && realized is > 0 and < 200,
                        "The collection picker recycles candidates after migration and excludes the current members");
                    VisualDescendants<CheckBox>(picker).Single(box => box.Name == "CollectionUnassignedOnly").IsChecked = true;
                    Check(candidates.Items.Count == 0, "The unassigned-only filter excludes mods that already belong to other collections");
                }
                finally
                {
                    picker.Hide();
                    await pickerTask;
                }
            }
            using var process=Process.GetCurrentProcess();
            string[] runtimeFiles = ["Microsoft.WindowsAppRuntime.dll", "Microsoft.UI.Xaml.dll"];
            var modules = process.Modules.Cast<ProcessModule>()
                .Where(m => runtimeFiles.Contains(m.ModuleName, StringComparer.OrdinalIgnoreCase)).ToArray();
            var bundleDirectory = AppContext.BaseDirectory;
            var runtimeDirectory = RuntimeEnvironment.GetRuntimeDirectory();
            await File.WriteAllTextAsync(Path.Combine(root, "runtime-evidence.json"), JsonSerializer.Serialize(new
            {
                OS = Environment.OSVersion.ToString(),
                ProcessPath = Environment.ProcessPath,
                BundleDirectory = bundleDirectory,
                RuntimeDirectory = runtimeDirectory,
                PeakWorkingSet = process.PeakWorkingSet64,
                Modules = modules.Select(m => new { m.ModuleName, m.FileName }),
            }));
            foreach (var file in runtimeFiles)
                Check(modules.Any(m => m.ModuleName.Equals(file, StringComparison.OrdinalIgnoreCase)
                        && IsSameRuntimeFile(m.FileName, Path.Combine(bundleDirectory, file))),
                    $"Application loads its bundled {file}");
            Check(IsSameRuntimeFile(Path.Combine(runtimeDirectory, "System.Private.CoreLib.dll"),
                    Path.Combine(bundleDirectory, "System.Private.CoreLib.dll")),
                "Application loads its bundled .NET runtime");
            Check(Path.GetFullPath(PortableInstallation.ProgramDirectory).Equals(
                Path.Combine(root, "WinUI"), StringComparison.OrdinalIgnoreCase), "Program files resolve to the portable installation");
        }
        catch(Exception error) { failure=error.ToString(); }
        var report=Path.Combine(root,"release-test-report.json");
        await File.WriteAllTextAsync(report+".tmp",JsonSerializer.Serialize(new{Passed=failure is null,Checks=checks,Error=failure}));
        File.Move(report+".tmp",report,true);_app.MainWindow!.Close();
    }

    private static bool IsSameRuntimeFile(string loaded, string expected)
    {
        if (!File.Exists(loaded) || !File.Exists(expected)) return false;
        if (Path.GetFullPath(loaded).Equals(Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase)) return true;

        // The Windows module path and the .NET extraction path can use different aliases for the same file.
        return ResolveRuntimeFilePath(loaded).Equals(ResolveRuntimeFilePath(expected), StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveRuntimeFilePath(string path)
    {
        using var handle = File.OpenHandle(path, share: FileShare.ReadWrite | FileShare.Delete);
        var buffer = new StringBuilder(32768);
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (length == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        if (length >= buffer.Capacity) throw new PathTooLongException(path);
        return buffer.ToString();
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint pathLength, uint flags);
}
