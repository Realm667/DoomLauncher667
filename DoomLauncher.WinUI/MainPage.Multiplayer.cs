using System.Collections.Concurrent;
using DoomLauncher.Modern.Core.Launch;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private CancellationTokenSource? _multiplayerCancellation;
    private DispatcherTimer? _multiplayerAutoTimer;
    private IReadOnlyList<MultiplayerServer> _servers = [];
    private (bool Lan, string Target)? _serverSource;
    private bool _multiplayerAutoRefresh;
    private bool? _lastMultiplayerBrowseLan;
    private string _multiplayerMaster = MultiplayerService.DefaultMaster;
    private int _multiplayerLanPort = 10666;
    private DateTimeOffset _lastMasterQuery = DateTimeOffset.MinValue;

    private MultiplayerServerTable? _multiplayerTable;
    private int _multiplayerGeneration;

    private async Task InitializeMultiplayerAsync()
    {
        var generation = ++_multiplayerGeneration;
        StopMultiplayerBrowsing();
        var previous = _multiplayerTable?.CaptureState();
        var definitions = await _app.NativeLibraryService.LoadLauncherDefinitionsAsync(_loadCancellation.Token);
        var settings = await ViewModel.LoadNativeSettingsAsync(_loadCancellation.Token);
        if (generation != _multiplayerGeneration) return;

        var resources = Application.Current.Resources;
        var panel = new StackPanel { Spacing = 14, Padding = new Thickness(0, 4, 18, 20) };
        TextBlock Heading(string text) => new() { Text = text, FontSize = 19, TextWrapping = TextWrapping.Wrap,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)resources["TextFillColorSecondaryBrush"] };
        Border Card(UIElement content)
        {
            var card = new Border { Child = content, Padding = new Thickness(16),
                Background = (Brush)resources["DoomSurfaceBrush"],
                BorderBrush = (Brush)resources["DoomSubtleStrokeBrush"], BorderThickness = new Thickness(1) };
            card.SetBinding(Border.CornerRadiusProperty, new Binding
            {
                Source = resources["DoomThemeAppearance"], Path = new PropertyPath("SquareCorners"),
                Converter = (IValueConverter)resources["DoomThemeCornerRadiusConverter"], ConverterParameter = "12",
            });
            return card;
        }
        StackPanel IconLabel(string glyph, string label) => new() { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { new FontIcon { Glyph = glyph, FontSize = 14 }, new TextBlock { Text = label } } };
        void SetButtonLabel(ButtonBase button, string glyph, string label)
        {
            button.Content = IconLabel(glyph, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        }
        Grid Fields(params FrameworkElement[] controls)
        {
            var grid = new Grid { ColumnSpacing = 12, RowSpacing = 10 };
            foreach (var control in controls) { control.HorizontalAlignment = HorizontalAlignment.Stretch; grid.Children.Add(control); }
            void Arrange(double width)
            {
                var columns = width >= 720 ? controls.Length : 1;
                if (grid.ColumnDefinitions.Count == columns) return;
                grid.ColumnDefinitions.Clear(); grid.RowDefinitions.Clear();
                for (var index = 0; index < columns; index++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                for (var index = 0; index < (controls.Length + columns - 1) / columns; index++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (var index = 0; index < controls.Length; index++) { Grid.SetColumn(controls[index], index % columns); Grid.SetRow(controls[index], index / columns); }
            }
            Arrange(1000); grid.SizeChanged += (_, args) => Arrange(args.NewSize.Width); return grid;
        }
        var master = new TextBox { Header = Strings["MasterServer"], Text = _multiplayerMaster, MaxLength = 255 };
        var scanPort = new NumberBox { Header = Strings["LanScanPort"], Value = _multiplayerLanPort, Minimum = 1, Maximum = 65535, SmallChange = 1 };
        var discoverySettings = new StackPanel { Spacing = 12, Children = { Fields(master, scanPort), Note(Strings["MultiplayerNotice"]) } };
        discoverySettings.MaxWidth = 390;
        var discoveryOptions = new Button { Flyout = new Flyout { Content = discoverySettings } };
        var internet = new Button { Style = (Style)resources["AccentButtonStyle"] };
        var lan = new Button();
        var cancel = new Button { Visibility = Visibility.Collapsed };
        var auto = new ToggleButton { Name = "AutoUpdateServers", IsChecked = _multiplayerAutoRefresh };
        SetButtonLabel(internet, "\uE774", Strings["BrowseInternet"]);
        SetButtonLabel(lan, "\uE968", Strings["BrowseLan"]);
        SetButtonLabel(auto, "\uE72C", Strings["AutoUpdateServers"]);
        SetButtonLabel(cancel, "\uE711", Strings["Cancel"]);
        SetButtonLabel(discoveryOptions, "\uE713", Strings["ConnectionSettings"]);
        ToolTipService.SetToolTip(auto, Strings["AutoUpdateServersHint"]);
        var autoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _multiplayerAutoTimer = autoTimer;
        var status = Note(string.Empty);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var errors = new InfoBar { IsOpen = false, IsClosable = true, Severity = InfoBarSeverity.Error };
        var progress = new ProgressBar { IsIndeterminate = true, Height = 3, Visibility = Visibility.Collapsed,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["DoomControlAccentBrush"] };
        var browseActions = new WrapPanel { Spacing = 8, Children = { internet, lan, auto, discoveryOptions, cancel } };
        var scanStatus = new StackPanel { Spacing = 5, Visibility = Visibility.Collapsed, Children = { status, progress } };
        panel.Children.Add(Card(new StackPanel { Spacing = 10, Children = { browseActions, scanStatus } }));
        panel.Children.Add(errors);

        var table = new MultiplayerServerTable(); _multiplayerTable = table; table.Configure(Strings, previous);
        table.SetServers(_servers, previous?.SelectedAddress);
        var tableCard = Card(table);
        var selectedTitle = Heading(Strings["SelectServer"]);
        var selectedSummary = Note(Strings["ServerSelectionHint"]);
        var requiredNames = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var technicalDetails = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontSize = 12, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas") };
        var required = new Expander { Header = Strings["RequiredMods"], Content = new ScrollViewer { Content = requiredNames, MaxHeight = 150 }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var technical = new Expander { Header = Strings["ServerConnectionDetails"], Content = new ScrollViewer { Content = technicalDetails, MaxHeight = 180 }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var ports = new ComboBox { Header = Strings["SourcePort"], ItemsSource = definitions.SourcePorts.Where(item => SaveGameService.SupportsManagedSaves(item.Executable)).ToArray(), DisplayMemberPath = "DisplayLabel", SelectedIndex = 0 };
        var iwads = new ComboBox { Header = Strings["Iwad"], ItemsSource = definitions.Iwads, DisplayMemberPath = "DisplayLabel", SelectedIndex = 0 };
        var join = new Button { Content = Strings["JoinServer"], Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var checkFiles = new Button { Content = Strings["CheckServerFiles"] };
        var getFiles = new Button { Content = Strings["GetRequiredMods"] };
        var definitionHint = Note(Strings["MultiplayerSetupRequired"]);
        var serverLaunch = Note(""); serverLaunch.Name = "AutomaticServerLaunchConfiguration";
        SetButtonLabel(join, "\uE768", Strings["JoinServer"]);
        join.HorizontalAlignment = HorizontalAlignment.Stretch;
        var fileActions = new WrapPanel { Spacing = 8, Children = { checkFiles, getFiles } };
        var serverInfo = new StackPanel { Spacing = 10, Children = { serverLaunch, definitionHint, join, fileActions, required, technical } };
        var joinPanel = new StackPanel { Spacing = 12, Children = { selectedTitle, selectedSummary, serverInfo } };
        var detailsCard = Card(joinPanel);
        detailsCard.Name = "MultiplayerServerDetails";
        detailsCard.VerticalAlignment = VerticalAlignment.Top;
        var browser = new Grid { Name = "MultiplayerBrowserLayout", ColumnSpacing = 14, RowSpacing = 14, Children = { tableCard, detailsCard } };
        browser.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        browser.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        browser.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sideColumn = new ColumnDefinition { Width = new GridLength(0) };
        browser.ColumnDefinitions.Add(sideColumn);
        void ArrangeBrowser(double width)
        {
            var sideBySide = width >= 980;
            sideColumn.Width = new GridLength(sideBySide ? Math.Clamp(width * 0.26, 300, 372) : 0);
            browser.ColumnSpacing = sideBySide ? 14 : 0;
            Grid.SetRow(detailsCard, sideBySide ? 0 : 1);
            Grid.SetColumn(detailsCard, sideBySide ? 1 : 0);
        }
        ArrangeBrowser(0);
        browser.SizeChanged += (_, args) => ArrangeBrowser(args.NewSize.Width);
        panel.Children.Add(browser);
        var browsing = false;
        (NativeSourcePortDefinition? Port, NativeIwadDefinition? Iwad) serverConfiguration = default;
        void UpdateActions()
        {
            var selected = table.SelectedServer is not null;
            join.IsEnabled = selected && serverConfiguration is { Port: not null, Iwad: not null };
            checkFiles.IsEnabled = getFiles.IsEnabled = selected;
            serverInfo.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            fileActions.Visibility = table.SelectedServer?.Files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            definitionHint.Visibility = selected && !join.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        }
        void SelectServer()
        {
            if (table.SelectedServer is not MultiplayerServer server)
            {
                selectedTitle.Text = Strings["SelectServer"]; selectedSummary.Text = Strings["ServerSelectionHint"];
                required.Visibility = technical.Visibility = Visibility.Collapsed;
                serverConfiguration = default;
                serverLaunch.Text = "Zandronum";
                UpdateActions(); return;
            }
            selectedTitle.Text = server.Name;
            selectedSummary.Text = $"{server.PlayersText} {Strings["Players"]} · {server.PingText}\n{server.GameMode} · {server.Map}"
                + (server.PasswordRequired ? "\n" + Strings["ServerPasswordNotice"] : "");
            required.Header = $"{Strings["RequiredMods"]} ({server.Files.Count})";
            requiredNames.Text = server.Files.Count == 0 ? Strings["NoAdditionalMods"] : string.Join('\n', server.Files.Select(file => file.Name));
            technicalDetails.Text = $"{Strings["Address"]}: {server.Endpoint}\nZandronum {server.Version}\n\n" + string.Join('\n', server.Files.Select(file => file.Name + "\nMD5: " + (file.Md5 ?? Strings["ChecksumUnavailable"])));
            required.Visibility = server.Files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            technical.Visibility = Visibility.Visible;
            serverConfiguration = ResolveServerConfiguration(definitions, settings.DefaultIwadId, server);
            serverLaunch.Text = $"{Strings["SourcePort"]}: {serverConfiguration.Port?.DisplayLabel ?? "Zandronum · " + Strings["NotSet"]}\n{Strings.Iwad}: {serverConfiguration.Iwad?.DisplayLabel ?? server.Iwad + " · " + Strings["NotSet"]}";
            UpdateActions();
        }
        table.SelectedServerChanged += (_, _) => SelectServer();
        SelectServer();
        async Task Browse(bool local)
        {
            if (browsing || generation != _multiplayerGeneration || ViewModel.ActiveSection != LibrarySection.Multiplayer) return;
            if (!local && DateTimeOffset.UtcNow - _lastMasterQuery < TimeSpan.FromSeconds(10))
            {
                scanStatus.Visibility = Visibility.Visible; status.Text = Strings["ServerQueryCooldown"]; return;
            }
            autoTimer.Stop();
            _lastMultiplayerBrowseLan = local;
            _multiplayerMaster = master.Text.Trim();
            if (double.IsFinite(scanPort.Value)) _multiplayerLanPort = (int)scanPort.Value;
            var source = (local, local ? _multiplayerLanPort.ToString() : _multiplayerMaster);
            var arrivals = new ConcurrentQueue<MultiplayerServer>();
            var published = _serverSource == source ? _servers.ToDictionary(server => server.AddressText) : new();
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
            _multiplayerCancellation = cancellation;
            void PublishArrivals()
            {
                if (arrivals.IsEmpty || generation != _multiplayerGeneration || ViewModel.ActiveSection != LibrarySection.Multiplayer) return;
                while (arrivals.TryDequeue(out var server)) published[server.AddressText] = server;
                _serverSource = source;
                _servers = published.Values.ToArray();
                table.SetServers(_servers);
            }
            var publication = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            publication.Tick += (_, _) => PublishArrivals();
            publication.Start();
            table.SetSearching(true);
            browsing = true; internet.IsEnabled = lan.IsEnabled = false; cancel.Visibility = Visibility.Visible;
            scanStatus.Visibility = progress.Visibility = Visibility.Visible; errors.IsOpen = false; UpdateActions();
            try
            {
                if (!local) _lastMasterQuery = DateTimeOffset.UtcNow;
                status.Text = Strings[local ? "FindingLanServers" : "FindingInternetServers"];
                var info = new Progress<string>(text => { if (browsing && !cancellation.IsCancellationRequested && generation == _multiplayerGeneration) status.Text = Strings["QueryingServers"] + " · " + text; });
                var result = local ? await MultiplayerService.BrowseLanAsync(_multiplayerLanPort, cancellation.Token, arrivals.Enqueue)
                    : await MultiplayerService.BrowseInternetAsync(_multiplayerMaster, info, cancellation.Token, arrivals.Enqueue);
                cancellation.Token.ThrowIfCancellationRequested();
                if (generation != _multiplayerGeneration) return;
                _serverSource = source;
                _servers = result; table.SetServers(result); status.Text = result.Count + " " + Strings["ServersFound"] + " · " + DateTime.Now.ToString("t");
            }
            catch (OperationCanceledException) { PublishArrivals(); status.Text = Strings["Cancelled"]; }
            catch (Exception error) { errors.Message = error.Message; errors.IsOpen = true; status.Text = Strings["ServerQueryFailed"]; }
            finally
            {
                publication.Stop();
                if (ReferenceEquals(_multiplayerCancellation, cancellation)) _multiplayerCancellation = null;
                browsing = false; internet.IsEnabled = lan.IsEnabled = true; cancel.Visibility = progress.Visibility = Visibility.Collapsed;
                table.SetSearching(false); UpdateActions();
                if (_multiplayerAutoRefresh && generation == _multiplayerGeneration && ViewModel.ActiveSection == LibrarySection.Multiplayer)
                    autoTimer.Start();
            }
        }
        internet.Click += async (_, _) => await Browse(false); lan.Click += async (_, _) => await Browse(true); cancel.Click += (_, _) => _multiplayerCancellation?.Cancel();
        autoTimer.Tick += async (_, _) =>
        {
            if (CanUseLibraryShortcuts && _multiplayerAutoRefresh && ViewModel.ActiveSection == LibrarySection.Multiplayer)
                await Browse(_lastMultiplayerBrowseLan ?? false);
        };
        auto.Click += async (_, _) =>
        {
            _multiplayerAutoRefresh = auto.IsChecked == true;
            autoTimer.Stop();
            if (!_multiplayerAutoRefresh || browsing) return;
            if (_lastMultiplayerBrowseLan is null) await Browse(false);
            else autoTimer.Start();
        };

        var hostPort = new NumberBox { Header = Strings["ServerPort"], Value = 10666, Minimum = 1, Maximum = 65535, SmallChange = 1 };
        var players = new NumberBox { Header = Strings["Players"], Minimum = 2, Maximum = 64, Value = 2, SmallChange = 1 };
        var mode = new ComboBox { Header = Strings["GameMode"], Items =
        {
            new ComboBoxItem { Tag = "coop", Content = Strings["ModeCooperative"] },
            new ComboBoxItem { Tag = "deathmatch", Content = Strings["ModeDeathmatch"] },
            new ComboBoxItem { Tag = "teamplay", Content = Strings["ModeTeamplay"] },
        } };
        mode.SelectedIndex = 0;
        var direct = new TextBox { Header = Strings["ServerAddress"], PlaceholderText = "192.168.1.10:10666", MaxLength = 255 };
        var joinDirect = new Button { Content = Strings["DirectConnect"], VerticalAlignment = VerticalAlignment.Bottom };
        var host = new Button { Content = Strings["HostLan"] };
        var allMods = ViewModel.CatalogItems.Where(item => item.Category == "Mod").OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var selectedMods = new HashSet<int>(); var replacingMods = false;
        var modFilter = new TextBox { PlaceholderText = Strings["Filter"] };
        var mods = new ListView { ItemsSource = allMods, DisplayMemberPath = nameof(LibraryItem.Title), SelectionMode = ListViewSelectionMode.Multiple, Height = 180 };
        var modCount = Note(string.Format(Strings["SelectedModsCount"], 0));
        mods.SelectionChanged += (_, args) =>
        {
            if (replacingMods) return;
            foreach (var item in args.AddedItems.OfType<LibraryItem>()) selectedMods.Add(item.GameFileId);
            foreach (var item in args.RemovedItems.OfType<LibraryItem>()) selectedMods.Remove(item.GameFileId);
            modCount.Text = string.Format(Strings["SelectedModsCount"], selectedMods.Count);
        };
        modFilter.TextChanged += (_, _) =>
        {
            replacingMods = true; mods.ItemsSource = allMods.Where(item => item.Title.Contains(modFilter.Text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            foreach (var item in mods.Items.OfType<LibraryItem>().Where(item => selectedMods.Contains(item.GameFileId))) mods.SelectedItems.Add(item);
            replacingMods = false;
        };
        LibraryItem[] ChosenMods() => allMods.Where(item => selectedMods.Contains(item.GameFileId)).ToArray();
        var optionalMods = new Expander { Header = Strings["HostModsNotice"], HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Spacing = 8, Children = { modFilter, mods, modCount } } };
        var hostPanel = new StackPanel { Spacing = 12, Children = { Heading(Strings["LaunchConfiguration"]), Fields(ports, iwads),
            Note(Strings["SharedLaunchConfiguration"]), optionalMods,
            Fields(hostPort, players, mode), host, Heading(Strings["DirectConnect"]), Fields(direct, joinDirect) } };
        panel.Children.Add(new Expander { Header = Strings["HostAndDirectConnect"], Content = hostPanel, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });

        async Task InspectFiles(MultiplayerServer server, bool download)
        {
            var matches = await MatchServerFilesAsync(server);
            if (download)
            {
                foreach (var missing in matches.Where(item => item.File is null)) await DownloadServerFileAsync(missing.Required);
                matches = await MatchServerFilesAsync(server);
            }
            var missingFiles = matches.Where(item => item.File is null).Select(item => item.Required.Name).ToArray();
            await ShowActionMessageAsync(Strings["CheckServerFiles"], missingFiles.Length == 0 ? Strings["ServerFilesReady"]
                : Strings["ServerFilesMissing"] + "\n\n" + string.Join('\n', missingFiles), Strings["Close"]);
        }
        async Task Join(MultiplayerServer? server)
        {
            var configuration = server is null ? (Port: ports.SelectedItem as NativeSourcePortDefinition, Iwad: iwads.SelectedItem as NativeIwadDefinition)
                : ResolveServerConfiguration(definitions, settings.DefaultIwadId, server);
            if (configuration is not { Port: { } source, Iwad: { } selectedIwad }) throw new InvalidOperationException(Strings["MultiplayerSetupRequired"]);
            var endpoint = server?.Endpoint ?? await MultiplayerService.ResolveAddressAsync(direct.Text, (int)hostPort.Value, _loadCancellation.Token);
            var files = server is null ? ChosenMods().Select(item => new MultiplayerFileMatch(new(item.FileName, null), new(item.GameFileId, ""), null)).ToArray() : await MatchServerFilesAsync(server);
            if (files.Any(item => item.File is null))
            {
                foreach (var missing in files.Where(item => item.File is null)) await DownloadServerFileAsync(missing.Required);
                files = await MatchServerFilesAsync(server!);
                if (files.Any(item => item.File is null)) throw new InvalidOperationException(Strings["ServerFilesMissing"] + "\n" + string.Join('\n', files.Where(item => item.File is null).Select(item => item.Required.Name)));
            }
            var notice = Strings["JoinServerNotice"] + "\n" + endpoint + "\n" + (server?.Version ?? "") + "\n" + source.DisplayLabel;
            if (server?.Files.Any(file => file.Md5 is null) == true) notice += "\n" + Strings["ServerChecksumsMissing"];
            if (await FeatureDialog(Strings["JoinServer"], Note(notice), Strings["JoinServer"]).ShowAsync() != ContentDialogResult.Primary) return;
            var baseGame = ViewModel.CatalogItems.FirstOrDefault(item => item.FileName.Equals(selectedIwad.ArchiveFileName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(Strings["MultiplayerSetupRequired"]);
            await ViewModel.LaunchFeatureRequestAsync(new GameLaunchRequest(baseGame.GameFileId, server?.Name ?? endpoint.ToString(), SourcePortId: source.SourcePortId,
                IwadId: selectedIwad.IwadId, Map: "", Skill: "", Multiplayer: new("join", endpoint.Address.ToString(), endpoint.Port, Mods: files.Select(item => item.File!).ToArray())), _loadCancellation.Token);
        }
        join.Click += async (_, _) => await FeatureActionAsync(() => Join(table.SelectedServer ?? throw new InvalidOperationException(Strings["SelectServer"])));
        checkFiles.Click += async (_, _) => await FeatureActionAsync(() => InspectFiles(table.SelectedServer ?? throw new InvalidOperationException(Strings["SelectServer"]), false));
        getFiles.Click += async (_, _) => await FeatureActionAsync(() => InspectFiles(table.SelectedServer ?? throw new InvalidOperationException(Strings["SelectServer"]), true));
        joinDirect.Click += async (_, _) => await FeatureActionAsync(() => Join(null));
        host.Click += async (_, _) => await FeatureActionAsync(async () =>
        {
            if (ports.SelectedItem is not NativeSourcePortDefinition source || iwads.SelectedItem is not NativeIwadDefinition selectedIwad) throw new InvalidOperationException(Strings["MultiplayerSetupRequired"]);
            var baseGame = ViewModel.CatalogItems.FirstOrDefault(item => item.FileName.Equals(selectedIwad.ArchiveFileName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(Strings["MultiplayerSetupRequired"]);
            var chosen = ChosenMods();
            if (await FeatureDialog(Strings["HostLan"], Note(Strings["HostLanNotice"] + "\n" + string.Join('\n', chosen.Select(item => item.Title))), Strings["HostLan"]).ShowAsync() != ContentDialogResult.Primary) return;
            await ViewModel.LaunchFeatureRequestAsync(new GameLaunchRequest(baseGame.GameFileId, "LAN", SourcePortId: source.SourcePortId, IwadId: selectedIwad.IwadId,
                Multiplayer: new("host", null, (int)hostPort.Value, (int)players.Value, (mode.SelectedItem as ComboBoxItem)?.Tag as string ?? "coop", chosen.Select(item => new MultiplayerModFile(item.GameFileId, "")).ToArray())), _loadCancellation.Token);
        });
        var pageScroll = new ScrollViewer { Content = panel, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        pageScroll.SizeChanged += (_, args) => table.SetListHeight(Math.Clamp(args.NewSize.Height * 0.60, 250, 560));
        MultiplayerHost.Content = pageScroll;
        if (_multiplayerAutoRefresh && ViewModel.ActiveSection == LibrarySection.Multiplayer) autoTimer.Start();
    }

    private void StopMultiplayerBrowsing()
    {
        _multiplayerAutoTimer?.Stop();
        _multiplayerCancellation?.Cancel();
    }

    internal static (NativeSourcePortDefinition? Port, NativeIwadDefinition? Iwad) ResolveServerConfiguration(
        LauncherDefinitionsData definitions, int? defaultIwadId, MultiplayerServer server)
    {
        var port = definitions.SourcePorts.Where(candidate => candidate.SourcePortId.HasValue
                && Path.GetFileNameWithoutExtension(candidate.Executable).Equals("zandronum", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(candidate => candidate.Version.Length > 0 &&
                (server.Version.Equals(candidate.Version, StringComparison.OrdinalIgnoreCase)
                    || server.Version.StartsWith(candidate.Version + "-", StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(candidate => Version.TryParse(candidate.Version.Split('-', 2)[0], out var version) ? version : new Version(0, 0))
            .FirstOrDefault();
        var requiredMd5 = server.Files.FirstOrDefault(file => file.Name.Equals(server.Iwad, StringComparison.OrdinalIgnoreCase))?.Md5;
        var iwad = definitions.Iwads.Where(candidate => candidate.IwadId.HasValue
                && candidate.InternalFileName.Equals(server.Iwad, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(requiredMd5) || candidate.Md5.Equals(requiredMd5, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(candidate => candidate.IwadId == defaultIwadId)
            .FirstOrDefault();
        return (port, iwad);
    }

    private async Task<MultiplayerFileMatch[]> MatchServerFilesAsync(MultiplayerServer server)
    {
        var settings = await ViewModel.LoadNativeSettingsAsync(_loadCancellation.Token);
        var root = Path.GetFullPath(Path.Combine(GetPortableRoot(), settings.GameFileDirectory));
        var candidates = ViewModel.CatalogItems.Where(item => item.Category == "Mod").Select(item => (item.GameFileId, Path.Combine(root, item.FileName))).ToArray();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        var result = await RunProgressDialogAsync(Strings["CheckServerFiles"], Strings["CheckingArchives"], progress => Task.Run(async () =>
        { var matches = await MultiplayerService.MatchFilesAsync(server, candidates, cancellation.Token); progress.Report(100); return matches; }, cancellation.Token), cancellation: cancellation);
        return result.ToArray();
    }

    private async Task DownloadServerFileAsync(ServerModFile required)
    {
        if (MultiplayerService.IsProtectedIwad(required.Name)) throw new InvalidOperationException(Strings["NoIwadDownload"]);
        var url = new TextBox { Header = Strings["HttpsUrl"], PlaceholderText = "https://…", Width = 570 };
        var panel = new StackPanel { Spacing = 12, Children = { new TextBlock { Text = required.Name + "\n" + Strings["ServerDownloadNotice"], TextWrapping = TextWrapping.Wrap, MaxWidth = 570 }, url } };
        var find = new Button { Content = Strings["SearchIdgames"] }; panel.Children.Add(find);
        var links = new ListView { DisplayMemberPath = nameof(IdGamesItem.MatchLabel), Height = 140 };
        find.Click += async (_, _) =>
        {
            find.IsEnabled = false;
            try { links.ItemsSource = await _app.IdGamesService.FindMatchesAsync(required.Name, Path.GetFileNameWithoutExtension(required.Name), _loadCancellation.Token); }
            catch (Exception error) { panel.Children.Add(new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap }); }
            finally { find.IsEnabled = true; }
        };
        panel.Children.Add(links);
        var dialog = FeatureDialog(Strings["DownloadRequiredMod"], panel, Strings["DownloadRequiredMod"]);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        var directory = Path.Combine(GetPortableRoot(), "Data", "Temp", "Multiplayer", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        var downloaded = Path.Combine(directory, required.Name);
        try
        {
            await RunProgressDialogAsync(Strings["DownloadRequiredMod"], required.Name, async progress =>
            {
                if (links.SelectedItem is IdGamesItem match) await _app.IdGamesService.DownloadAsync(match, downloaded, progress, cancellation.Token);
                else await MultiplayerDownloadService.DownloadAsync(url.Text, downloaded, progress, cancellation.Token);
                return true;
            }, cancellation: cancellation);
            var prepared = await MultiplayerDownloadService.VerifyAndPrepareAsync(downloaded, required, cancellation.Token);
            await _app.NativeLibraryService.ImportAsync(prepared, ImportFileConflictResolution.Fail, cancellation.Token);
            await ViewModel.RefreshAsync(_loadCancellation.Token);
        }
        finally { foreach (var file in Directory.EnumerateFiles(directory)) File.Delete(file); Directory.Delete(directory); }
    }
}
