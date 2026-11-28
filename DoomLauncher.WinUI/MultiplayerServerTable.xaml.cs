using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DoomLauncher.WinUI;

public sealed record ServerTableState(string Search, bool PopulatedOnly, bool HideFull, ServerSortColumn Sort, bool Descending, string? SelectedAddress);

public sealed partial class MultiplayerServerTable : UserControl
{
    // One column definition drives headers and every virtualized row.
    private static readonly (ServerSortColumn Sort, string Label, double Width, bool Star)[] Columns =
    [
        (ServerSortColumn.Name, "ServerName", 1, true), (ServerSortColumn.Players, "Players", 70, false),
        (ServerSortColumn.GameMode, "GameMode", 116, false), (ServerSortColumn.Map, "Map", 74, false),
        (ServerSortColumn.Iwad, "IWAD", 96, false), (ServerSortColumn.Version, "EngineVersion", 105, false),
        (ServerSortColumn.Ping, "Ping", 58, false), (ServerSortColumn.Password, "Password", 70, false),
        (ServerSortColumn.Address, "Address", 150, false),
    ];
    private static readonly double MinimumTableWidth =
        Columns.Sum(column => column.Star ? 210 : column.Width) + 8 * (Columns.Length - 1) + 28;
    private IReadOnlyList<MultiplayerServer> _servers = [];
    private readonly ReconciledCollection<MultiplayerServer> _visibleServers = new();
    private bool _searching;
    private readonly Windows.UI.ViewManagement.AccessibilitySettings _accessibility = new();
    private readonly SolidColorBrush[] _darkMetrics = MetricBrushes(0x57CA82, 0x9DDB50, 0xF4D461, 0xFFA664, 0xFC8282, 0xA4A4AC);
    private readonly SolidColorBrush[] _lightMetrics = MetricBrushes(0x166C3A, 0x4D6800, 0x785900, 0x984204, 0xA52137, 0x595961);
    private UiText? _strings;
    private bool _updating;
    private ServerSortColumn _sort = ServerSortColumn.Players;
    private bool _descending = true;
    public event EventHandler? SelectedServerChanged;
    public MultiplayerServer? SelectedServer => ServerList.SelectedItem as MultiplayerServer;
    internal ListView Rows => ServerList;
    internal string FilterText { get => Search.Text; set => Search.Text = value; }
    internal IReadOnlyList<Button> HeaderButtons => Headers.Children.OfType<Button>().ToArray();

    public MultiplayerServerTable()
    {
        InitializeComponent();
        TableContent.MinWidth = MinimumTableWidth;
        SetColumns(Headers);
        ServerList.ItemsSource = _visibleServers;
    }
    public void Configure(UiText strings, ServerTableState? previous = null)
    {
        _strings = strings; DataContext = strings; Headers.Children.Clear();
        foreach (var (column, label, _, _) in Columns)
        {
            var button = new Button
            {
                Tag = column,
                Style = (Style)Application.Current.Resources["DataTableHeaderButtonStyle"],
                HorizontalContentAlignment = column is ServerSortColumn.Players or ServerSortColumn.Ping
                    ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Padding = new Thickness(0),
            };
            ToolTipService.SetToolTip(button, strings["SortServers"]); Grid.SetColumn(button, Headers.Children.Count);
            button.Click += (_, _) => SortBy(column); Headers.Children.Add(button);
        }
        if (previous is not null)
        {
            _updating = true; Search.Text = previous.Search; PopulatedOnly.IsChecked = previous.PopulatedOnly; HideFull.IsChecked = previous.HideFull;
            _sort = previous.Sort; _descending = previous.Descending; _updating = false;
        }
        Apply();
    }
    public ServerTableState CaptureState() => new(Search.Text, PopulatedOnly.IsChecked == true, HideFull.IsChecked == true, _sort, _descending, SelectedServer?.AddressText);
    public void SetServers(IReadOnlyList<MultiplayerServer> servers, string? selectedAddress = null)
    { _servers = servers; Apply(selectedAddress); }

    public void SetSearching(bool searching)
    {
        _searching = searching;
        UpdateEmptyMessage(_visibleServers.Count);
    }
    internal void SelectAddress(string address) => ServerList.SelectedItem = ServerList.Items.OfType<MultiplayerServer>().FirstOrDefault(server => server.AddressText == address);
    internal void SortBy(ServerSortColumn column)
    { _descending = _sort == column ? !_descending : column == ServerSortColumn.Players; _sort = column; Apply(); }
    private static void SetColumns(Grid grid)
    {
        grid.ColumnDefinitions.Clear();
        foreach (var (_, _, width, star) in Columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, star ? GridUnitType.Star : GridUnitType.Pixel) });
    }
    private void ServerRow_Loaded(object sender, RoutedEventArgs args)
    {
        var grid = (Grid)sender; SetColumns(grid); UpdateServerRow(grid);
    }
    private void ServerRow_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    { if (sender.IsLoaded) UpdateServerRow((Grid)sender); }
    private void ServerRow_ThemeChanged(FrameworkElement sender, object args)
    { if (sender.IsLoaded) UpdateServerRow((Grid)sender); }
    private void UpdateServerRow(Grid grid)
    {
        if (_strings is not null && grid.DataContext is MultiplayerServer server)
        {
            var icon = grid.Children.OfType<FontIcon>().Single();
            var description = _strings[server.PasswordRequired ? "PasswordProtected" : "NoPasswordRequired"];
            ToolTipService.SetToolTip(icon, description); Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(icon, description);
            var players = (TextBlock)grid.Children[1];
            var ping = (TextBlock)grid.Children[6];
            if (_accessibility.HighContrast)
            {
                players.ClearValue(TextBlock.ForegroundProperty);
                ping.ClearValue(TextBlock.ForegroundProperty);
                return;
            }
            var palette = grid.ActualTheme == ElementTheme.Light ? _lightMetrics : _darkMetrics;
            players.Foreground = palette[server.Players > 0 ? 0 : 5];
            ping.Foreground = palette[server.Ping switch { <= 45 => 0, <= 85 => 1, <= 130 => 2, <= 200 => 3, _ => 4 }];
        }
    }

    private static SolidColorBrush[] MetricBrushes(params int[] colors) => colors.Select(color =>
        new SolidColorBrush(Color.FromArgb(255, (byte)(color >> 16), (byte)(color >> 8), (byte)color))).ToArray();
    private void Viewport_SizeChanged(object sender, SizeChangedEventArgs args) =>
        TableContent.Width = Math.Max(MinimumTableWidth, args.NewSize.Width);
    private void Filter_Changed(object sender, RoutedEventArgs args) { if (!_updating && _strings is not null) Apply(); }
    private void Selection_Changed(object sender, SelectionChangedEventArgs args) { if (!_updating) SelectedServerChanged?.Invoke(this, EventArgs.Empty); }
    private void Apply(string? address = null)
    {
        if (_strings is null) return;
        var prior = SelectedServer; address ??= prior?.AddressText;
        var rows = MultiplayerBrowserQuery.Apply(_servers, Search.Text, PopulatedOnly.IsChecked == true, HideFull.IsChecked == true, _sort, _descending);
        _updating = true;
        try
        {
            CollectionReconciler.Apply(_visibleServers, rows);
            ServerList.SelectedItem = rows.FirstOrDefault(server => server.AddressText == address);
        }
        finally { _updating = false; }
        UpdateEmptyMessage(rows.Count);
        Summary.Text = string.Format(_strings["ServerCount"], rows.Count, _servers.Count);
        foreach (var button in Headers.Children.OfType<Button>())
        {
            var column = (ServerSortColumn)button.Tag; var definition = Columns.First(item => item.Sort == column);
            var label = _strings[definition.Label] + (_sort == column ? _descending ? " ▼" : " ▲" : "");
            button.Content = label; Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        }
        if (prior != SelectedServer) SelectedServerChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateEmptyMessage(int visibleRows)
    {
        if (_strings is null) return;
        EmptyMessage.Text = _strings[_servers.Count > 0 ? "NoMatchingServers" : _searching ? "QueryingServers" : "ServerBrowserEmpty"];
        EmptyMessage.Visibility = visibleRows == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
