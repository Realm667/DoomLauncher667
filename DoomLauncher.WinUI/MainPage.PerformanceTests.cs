using System.Diagnostics;
using System.Collections.Specialized;
using System.Text.Json;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    // Explicit, marked synthetic installations only. Includes the real ItemsSource,
    // selection bindings and native layout, rather than timing a detached LINQ query.
    private async Task RunPerformanceChecksAsync()
    {
        if (!Environment.GetCommandLineArgs().Any(arg => arg is "--ui-performance-test" or "--ui-startup-test" or "--ui-collection-test" or "--ui-refresh-visual-test" or "--ui-version-group-performance-test" or "--ui-library-source-test")) return;
        var root = Environment.GetEnvironmentVariable("DOOMLAUNCHER_UI_TEST_ROOT");
        if (root is null || !File.Exists(Path.Combine(root, ".ui-test-instance"))
            || !Path.GetFullPath(GetPortableRoot()).TrimEnd('\\').Equals(Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Performance tests require an isolated marked installation.");
        var results = new Dictionary<string, List<double>>();
        var checks = new List<string>();
        var failedChecks = new List<string>();
        var diagnostics = new Dictionary<string, double> { ["rasterization-scale"] = XamlRoot.RasterizationScale };
        void Check(bool condition, string name)
        { if (!condition) failedChecks.Add(name); else checks.Add(name); }
        async Task Layout()
        {
            for (var i = 0; i < 3; i++)
            {
                var done = new TaskCompletionSource();
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                { GameList.UpdateLayout(); GameGrid.UpdateLayout(); done.SetResult(); });
                await done.Task;
            }
            // Dispatcher-idle alone precedes native scroll/layout commits.
            // Observe two real frames before timing completion or reading state.
            for (var i = 0; i < 2; i++)
            {
                var frame = new TaskCompletionSource();
                EventHandler<object>? rendered = null;
                rendered = (_, _) => frame.TrySetResult();
                CompositionTarget.Rendering += rendered;
                try { await frame.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { CompositionTarget.Rendering -= rendered; }
            }
        }
        async Task Measure(string name, Func<Task> action)
        {
            var clock = Stopwatch.StartNew();
            await action(); await Layout();
            if (!results.TryGetValue(name, out var values)) results[name] = values = [];
            values.Add(clock.Elapsed.TotalMilliseconds);
        }
        async Task Navigate(LibrarySection section)
        {
            ShellNavigation.SelectedItem = ShellNavigation.MenuItems.OfType<NavigationViewItem>()
                .Single(item => item.Tag?.ToString() == section.ToString());
            await Layout();
        }
        async Task CheckSortFocusAsync()
        {
            ViewModel.SelectedGame = ViewModel.Games[10]; SyncSelection();
            GameList.ScrollIntoView(ViewModel.SelectedGame); await Layout();
            var entered = ((Control)GameList.ContainerFromItem(ViewModel.SelectedGame)).Focus(FocusState.Keyboard);
            // ScrollIntoView and focus may initiate a native scroll after UpdateLayout.
            await Task.Delay(250); await Layout();
            var focusedId = ViewModel.SelectedGame.GameFileId;
            diagnostics["sort-viewport-before"] = FindDescendant<ScrollViewer>(GameList)?.VerticalOffset ?? 0;
            ViewModel.SetSortOrder(LibrarySortOrder.Title, true); SyncSelection(); await Layout();
            await Task.Delay(250); await Layout();
            diagnostics["sort-viewport-after"] = FindDescendant<ScrollViewer>(GameList)?.VerticalOffset ?? 0;
            var focusInList = false;
            for (var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
                 focused is not null; focused = VisualTreeHelper.GetParent(focused))
                if (ReferenceEquals(focused, GameList)) { focusInList = true; break; }
            Check(focusInList && ViewModel.SelectedGame.GameFileId == focusedId, "Sort retains keyboard context and selected mod");
            diagnostics["sort-focus-entered"] = entered ? 1 : 0;
            diagnostics["sort-focus-in-list"] = focusInList ? 1 : 0;
            diagnostics["sort-selected-mod-retained"] = ViewModel.SelectedGame.GameFileId == focusedId ? 1 : 0;
        }
        string? error = null;
        try
        {
            await Layout();
            results["process-start-to-library"] = [(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds];
            var count = ViewModel.Games.Count;
            if (Environment.GetCommandLineArgs().Contains("--ui-version-group-performance-test"))
            {
                ViewModel.SetCategoryFilter(LibraryCategoryFilter.Iwads); SyncSelection(); await Layout();
                Check(ViewModel.ListRows.Count==1 && ViewModel.Games.Count==count,"Stress entries collapse without merging concrete IDs");
                var header=ViewModel.ListRows.Single();
                for(var run=0;run<3;run++)
                {
                    await Measure("expand-versions",async()=> {await ViewModel.ToggleVersionGroupAsync(header,true);SyncSelection();});
                    Check(GameList.ItemsPanelRoot is ItemsStackPanel && ViewModel.ListRows.Count==count+1,"Expanded group uses the native virtualized flat panel");
                    diagnostics["group-realized"]=Enumerable.Range(0,GameList.Items.Count).Count(i=>GameList.ContainerFromIndex(i)!=null);
                    Check(diagnostics["group-realized"]<Math.Min(100,count),"Expanded version children stay virtualized");
                    var selected=header.VersionMembers.Last();ViewModel.SelectedGame=selected;SyncSelection();await Layout();
                    await Measure("collapse-versions",async()=>{await ViewModel.ToggleVersionGroupAsync(header,false);SyncSelection();});
                    Check(ReferenceEquals(ViewModel.SelectedGame,selected) && ReferenceEquals(GameList.SelectedItem,header),"Large collapse preserves concrete launch target and its group highlight");
                }
                await Measure("version-search",()=>{ViewModel.Filter("1.8");SyncSelection();return Task.CompletedTask;});
                Check(ViewModel.ListRows.Skip(1).All(item=>item.Version=="1.8"),"Large version search exposes only matching children");
                await Measure("clear-version-search",()=>{ViewModel.Filter("");SyncSelection();return Task.CompletedTask;});
                Check(ViewModel.ListRows.Count==1,"Large search clear restores prior collapse state");
                return;
            }
            if (ViewModel.HasError)
                throw new InvalidOperationException(ViewModel.ErrorMessage);
            Check(count >= 65 && GameList.ContainerFromIndex(0) is not null, "Library is rendered");
            var realized = Enumerable.Range(0, count).Count(i => GameList.ContainerFromIndex(i) is not null);
            Check(realized < Math.Min(100, count), $"List virtualization: {realized}/{count}");
            if (Environment.GetCommandLineArgs().Contains("--ui-library-source-test"))
            {
                Check(await VerifyLibraryRowsWhileScrollingAsync(Layout), "Filtering while scrolling publishes one complete row snapshot");
                ViewModel.Filter(""); SyncSelection(); await Layout();
                await CheckSortFocusAsync();
                return;
            }
            if (Environment.GetCommandLineArgs().Contains("--ui-startup-test"))
            {
                foreach (var (stage, milliseconds) in _app.StartupTimings)
                    diagnostics[$"startup-{stage}"] = milliseconds;
                if (Environment.GetCommandLineArgs().Contains("--ui-input-latency-test"))
                    results["bootstrap-to-input"] = [await MeasurePortableInputAsync(Layout, Measure, Check, diagnostics)];
                return;
            }
            if (Environment.GetCommandLineArgs().Contains("--ui-refresh-visual-test"))
            {
                _app.MainWindow!.AppWindow.Resize(new Windows.Graphics.SizeInt32(
                    (int)(1440 * XamlRoot.RasterizationScale), (int)(900 * XamlRoot.RasterizationScale)));
                await Layout();
                ViewModel.SelectedGame = ViewModel.Games[2]; SyncSelection();
                FindDescendant<ScrollViewer>(GameList)?.ChangeView(null, 0, null, true); await Layout();
                var visualSelectedId = ViewModel.SelectedGame.GameFileId;
                await ViewModel.RefreshAsync(); await Layout();
                Check(ViewModel.SelectedGame.GameFileId == visualSelectedId && ReferenceEquals(GameList.SelectedItem, ViewModel.SelectedGame),
                    "Refresh retains native selection");
                FindDescendant<ScrollViewer>(GameList)?.ChangeView(null, 0, null, true); await Layout();
                await CapturePolishAsync(Path.Combine(root, "refresh-selection.png"), 1);
                return;
            }
            if (Environment.GetCommandLineArgs().Contains("--ui-collection-test"))
            {
                await Measure("open-collection", () => Navigate(LibrarySection.Collections));
                var lists = Descendants(CollectionListHost).OfType<ListView>().ToArray();
                diagnostics["collection-realized"] = lists.Sum(list => Enumerable.Range(0, list.Items.Count).Count(i => list.ContainerFromIndex(i) is not null));
                diagnostics["collection-items"] = lists.Sum(list => list.Items.Count);
                if (Environment.GetCommandLineArgs().Contains("--assert-collection-virtualization"))
                    Check(diagnostics["collection-realized"] < Math.Min(100, diagnostics["collection-items"]), "Collection rows are virtualized");
                return;
            }
            _showCollectionList = true;
            var collectionGroups = ViewModel.CollectionGroups;
            for (var run = 0; run < 3; run++)
            {
                await Measure("search", () => { ViewModel.Filter("Seed 010"); SyncSelection(); return Task.CompletedTask; });
                Check(ViewModel.Games.Count > 0 && ViewModel.Games.All(g => g.Title.Contains("Seed 010")), "Search results");
                await Measure("clear-search", () => { ViewModel.Filter(""); SyncSelection(); return Task.CompletedTask; });
                Check(ViewModel.Games.Count == count, "Clear restores all entries");
                await Measure("reverse-sort", () => { ViewModel.SetSortOrder(LibrarySortOrder.Title, true); SyncSelection(); return Task.CompletedTask; });
                var selected = ViewModel.Games[20]; ViewModel.SelectedGame = selected; SyncSelection();
                FindDescendant<ScrollViewer>(GameList)?.ChangeView(null, 500, null, true); await Layout();
                var offset = FindDescendant<ScrollViewer>(GameList)?.VerticalOffset ?? 0;
                await Measure("collections-return", async () =>
                {
                    await Navigate(LibrarySection.Collections);
                    var lists = Descendants(CollectionListHost).OfType<ListView>().ToArray();
                    diagnostics["collection-realized"] = lists.Sum(list => Enumerable.Range(0, list.Items.Count).Count(i => list.ContainerFromIndex(i) is not null));
                    diagnostics["collection-items"] = lists.Sum(list => list.Items.Count);
                    await Navigate(LibrarySection.Library);
                });
                Check(ReferenceEquals(ViewModel.SelectedGame, selected), "Navigation retains selected instance");
                Check(Math.Abs((FindDescendant<ScrollViewer>(GameList)?.VerticalOffset ?? 0) - offset) < 5, "Navigation retains scroll");
                await Measure("details-options", () => ViewModel.LoadLaunchOptionsAsync());
            }
            diagnostics["collection-groups-retained"] = ReferenceEquals(collectionGroups, ViewModel.CollectionGroups) ? 1 : 0;
            var selectedId = ViewModel.SelectedGame.GameFileId;
            var refreshOffset = FindDescendant<ScrollViewer>(GameList)?.VerticalOffset ?? 0;
            await Measure("refresh-catalog", () => ViewModel.RefreshAsync());
            Check(ViewModel.SelectedGame.GameFileId == selectedId && ReferenceEquals(GameList.SelectedItem, ViewModel.SelectedGame), "Refresh retains native selection");
            Check(Math.Abs((FindDescendant<ScrollViewer>(GameList)?.VerticalOffset ?? 0) - refreshOffset) < 5, "Refresh retains viewport");
            await CheckSortFocusAsync();
            // Reordering can move the visible anchor. Selection and keyboard
            // context remain invariant; navigation and refresh have separate
            // strict viewport checks.
            await Measure("import-archive", async () =>
            {
                var result = await ViewModel.ImportFilesAsync([new(Path.Combine(root, "UIInputs", "ui-alpha.zip"), ImportFileConflictResolution.Fail)], null, default);
                Check(result.Imported == 1, "Archive import succeeds");
            });
            for (var run = 0; run < 3; run++)
                await Measure("refresh-metadata-artwork", () => ViewModel.ApplySelectedIdGamesMetadataAsync(new IdGamesItem
                { Id = 667, Title = "UI Alpha", Author = "Synthetic mapper", Description = "Deterministic metadata payload", Directory = "levels/doom2/", FileName = "ui-alpha.zip" }));
            await Navigate(LibrarySection.Library);
            ViewModel.Filter(""); ViewModel.SetSortOrder(LibrarySortOrder.Title); SyncSelection(); await Layout();
            ViewModeButton_Click(this, new RoutedEventArgs()); await Layout();
            Check(diagnostics["collection-realized"] < Math.Min(100, diagnostics["collection-items"]), "Collection overview remains virtualized");
            Check(GameGrid.ContainerFromIndex(0) is not null && Enumerable.Range(0, ViewModel.Games.Count).Count(i => GameGrid.ContainerFromIndex(i) is not null) < 100,
                "Tile virtualization is retained");
            ViewModeButton_Click(this, new RoutedEventArgs()); await Layout();
        }
        catch (Exception exception) { error = exception.ToString(); }
        finally
        {
            var report = Path.Combine(root, "performance-report.json");
            await File.WriteAllTextAsync(report + ".tmp", JsonSerializer.Serialize(new
            { Passed = error is null && failedChecks.Count == 0, Error = error, FailedChecks = failedChecks, Checks = checks, Diagnostics = diagnostics, MeasurementsMs = results,
              MediansMs = results.ToDictionary(p => p.Key, p => p.Value.Order().ElementAt(p.Value.Count / 2)) }, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(report + ".tmp", report, true);
            if (!Environment.GetCommandLineArgs().Contains("--keep-test-window")) _app.MainWindow!.Close();
        }
    }

    private async Task<bool> VerifyLibraryRowsWhileScrollingAsync(Func<Task> layout)
    {
        var source = (ReconciledCollection<LibraryItem>)GameList.ItemsSource;
        var changes = 0;
        var completed = false;
        void RowsChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            changes++;
            completed = args.Action == NotifyCollectionChangedAction.Reset && source.SequenceEqual(ViewModel.ListRows);
        }

        source.CollectionChanged += RowsChanged;
        try
        {
            var scroller = FindDescendant<ScrollViewer>(GameList)!;
            scroller.ChangeView(null, scroller.ScrollableHeight, null, false);
            ViewModel.Filter("Seed 010");
            await layout();
            return changes == 1 && completed && ReferenceEquals(source, GameList.ItemsSource)
                && GameList.Items.Cast<LibraryItem>().SequenceEqual(ViewModel.ListRows);
        }
        finally { source.CollectionChanged -= RowsChanged; }
    }

    private async Task<double> MeasurePortableInputAsync(Func<Task> layout, Func<string, Func<Task>, Task> measure,
        Action<bool, string> check, IDictionary<string, double> diagnostics)
    {
        var input = FindDescendant<TextBox>(SearchBox)
            ?? throw new InvalidOperationException("The library search field is missing.");
        if (!input.Focus(FocusState.Keyboard) || GameList.ContainerFromIndex(0) is null)
            throw new InvalidOperationException("The library cannot accept input.");
        var started = long.Parse(Environment.GetEnvironmentVariable("DOOMLAUNCHER_TEST_START_TICKS")!);
        var startup = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        LibraryItem FixtureGame(string variable)
        {
            var title = Environment.GetEnvironmentVariable(variable);
            var game = ViewModel.Games.Single(item => item.Title == title);
            if (!game.CorrectTitlePixelAspect)
                throw new InvalidOperationException($"Expected an existing 320x200 title picture for '{title}'.");
            return game;
        }
        var first = FixtureGame("DOOMLAUNCHER_TEST_FIRST_TITLE");
        var second = FixtureGame("DOOMLAUNCHER_TEST_SECOND_TITLE");
        var viewport = (ArtworkViewport)LibraryDetailsPane.FindName("DetailsArtworkViewport");
        var displayed = viewport.Children.OfType<Image>().Single();
        bool DetailsReady(LibraryItem item) =>
            ReferenceEquals(GameList.SelectedItem, item) && ReferenceEquals(ViewModel.SelectedGame, item)
            && displayed.ActualWidth > 0 && displayed.Source is Microsoft.UI.Xaml.Media.Imaging.BitmapImage { PixelWidth: > 0 } source
            && source.UriSource == new Uri(item.CatalogEntry.DetailArtworkPath)
            && Descendants(LibraryDetailsPane).OfType<TextBlock>().Any(label => label.Text == item.Title && label.ActualWidth > 0);
        void EnterText(string text) { input.SelectAll(); input.SelectedText = text; }
        bool ShowsSearchResult(LibraryItem item) =>
            ViewModel.Games.Count == 1 && ReferenceEquals(ViewModel.Games[0], item)
            && GameList.ContainerFromItem(item) is ListViewItem { ActualWidth: > 0 } row
            && Descendants(row).OfType<TextBlock>().Any(label => label.Tag as string == "LibraryRowTitle"
                && label.ActualWidth > 0 && label.Inlines.OfType<Microsoft.UI.Xaml.Documents.Run>()
                    .Any(run => run.Text == item.LibraryListTitle));
        if (Environment.GetCommandLineArgs().Contains("--ui-first-search-test"))
        {
            await MeasureFrame("first-search", () => EnterText(first.Title),
                () => ShowsSearchResult(first) && DetailsReady(first));
            check(ShowsSearchResult(first) && DetailsReady(first), "First search displays its result, selection and preview");
            return startup;
        }
        await MeasureFrame("first-selection", () => GameList.SelectedItem = first, () => DetailsReady(first));
        await MeasureFrame("selection", () => GameList.SelectedItem = second, () => DetailsReady(second));
        GameList.SelectedItem = first;
        GameList.SelectedItem = second;
        await Until(() => DetailsReady(second), "rapid selection");
        await layout();
        check(DetailsReady(second), "A rapid selection change displays the final title and preview");

        var query = first.Title;
        await MeasureFrame("search-input", () => EnterText(query), () => ShowsSearchResult(first));
        EnterText("zzzz");
        await Task.Delay(15);
        EnterText(second.Title[..Math.Min(2, second.Title.Length)]);
        await Task.Delay(15);
        EnterText(second.Title);
        await Until(() => ViewModel.Games.Count == 1 && DetailsReady(second), "rapid typing");
        await layout();
        check(ViewModel.Games.Single() == second && DetailsReady(second), "Rapid typing displays the final result, selection and preview");
        diagnostics["classic-previews-sharing-list-bitmap"] =
            new[] { first, second }.Count(item => ReferenceEquals(item.CurrentImage, item.Artwork));
        var filterClock = Stopwatch.StartNew();
        ViewModel.Filter(query);
        SyncSelection();
        diagnostics["synchronous-filter-and-selection-ms"] = filterClock.Elapsed.TotalMilliseconds;

        return startup;

        Task MeasureFrame(string name, Action inputAction, Func<bool> ready) => measure(name, async () =>
        {
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var clock = new Stopwatch();
            void Rendered(object? sender, object args)
            {
                if (!ready() || frame.Task.IsCompleted) return;
                diagnostics[name + "-frame-ms"] = clock.Elapsed.TotalMilliseconds;
                frame.TrySetResult();
            }
            CompositionTarget.Rendering += Rendered;
            try
            {
                clock.Start();
                inputAction();
                diagnostics[name + "-handler-ms"] = clock.Elapsed.TotalMilliseconds;
                await frame.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { CompositionTarget.Rendering -= Rendered; }
        });

        async Task Until(Func<bool> ready, string condition)
        {
            var wait = Stopwatch.StartNew();
            while (!ready())
            {
                if (wait.Elapsed > TimeSpan.FromSeconds(8))
                    throw new TimeoutException($"Waiting for {condition} (input '{input.Text}', selected '{ViewModel.SelectedGame.Title}', rows {ViewModel.Games.Count}).");
                await Task.Delay(8);
            }
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
