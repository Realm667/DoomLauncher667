using System.ComponentModel;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;

namespace DoomLauncher.WinUI.Models;

public sealed class ListColumnLayout : INotifyPropertyChanged
{
    private static readonly IReadOnlyDictionary<string, (double Preferred, double Minimum)> ColumnWidths =
        new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Artwork"] = (72, 72),
            ["Title"] = (280, 172),
            ["Author"] = (160, 104),
            ["ReleaseDate"] = (106, 106),
            ["Maps"] = (50, 50),
            ["Rating"] = (72, 72),
            ["Downloaded"] = (120, 120),
            ["SourcePort"] = (140, 104),
            ["Playtime"] = (76, 76),
            ["Finished"] = (90, 90),
            ["Favorites"] = (90, 68),
        };
    private static readonly IReadOnlyList<string> LibraryColumns = UserLibraryState.DefaultVisibleColumns
        .Where(column => column != "Downloaded").ToArray();
    private readonly HashSet<string> _visible = new(
        UserLibraryState.DefaultVisibleColumns,
        StringComparer.OrdinalIgnoreCase);

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IncludeDownloaded { get; set; } = true;
    public IReadOnlyList<string> AvailableColumns => IncludeDownloaded
        ? UserLibraryState.DefaultVisibleColumns : LibraryColumns;

    private double _availableWidth;
    private double _fitRatio = 1;
    private double _extraTitleWidth;

    public GridLength ArtworkWidth => Width("Artwork");
    public GridLength TitleWidth => Width("Title");
    public GridLength AuthorWidth => Width("Author");
    public GridLength ReleaseDateWidth => Width("ReleaseDate");
    public GridLength MapsWidth => Width("Maps");
    public GridLength RatingWidth => Width("Rating");
    public GridLength DownloadedWidth => Width("Downloaded");
    public GridLength SourcePortWidth => Width("SourcePort");
    public GridLength PlaytimeWidth => Width("Playtime");
    public GridLength FinishedWidth => Width("Finished");
    public GridLength FavoritesWidth => Width("Favorites");

    public void SetAvailableWidth(double width)
    {
        if (Math.Abs(_availableWidth - width) < 0.25) return;
        _availableWidth = width;
        NotifyAll();
    }

    public IReadOnlySet<string> VisibleColumns => _visible;

    public void Apply(IEnumerable<string> columns)
    {
        _visible.Clear();
        foreach (var column in columns)
            if (AvailableColumns.Contains(column, StringComparer.OrdinalIgnoreCase))
                _visible.Add(column);
        if (_visible.Count == 0)
            _visible.Add("Title");
        NotifyAll();
    }

    public bool Toggle(string column, bool visible)
    {
        if (!AvailableColumns.Contains(column, StringComparer.OrdinalIgnoreCase))
            return false;
        if (visible)
            _visible.Add(column);
        else if (_visible.Count == 1 && _visible.Contains(column))
            return false;
        else
            _visible.Remove(column);
        NotifyAll();
        return true;
    }

    private bool IsVisible(string column) => (IncludeDownloaded || column != "Downloaded") && _visible.Contains(column);

    private GridLength Width(string column)
    {
        if (!IsVisible(column))
            return new GridLength(0);

        var size = ColumnWidths[column];
        var width = size.Minimum + (size.Preferred - size.Minimum) * _fitRatio;
        return new GridLength(column == "Title" ? width + _extraTitleWidth : width);
    }

    private void NotifyAll()
    {
        var visible = ColumnWidths.Where(entry => IsVisible(entry.Key)).Select(entry => entry.Value).ToArray();
        var preferred = visible.Sum(size => size.Preferred);
        var minimum = visible.Sum(size => size.Minimum);
        _fitRatio = _availableWidth <= 0 || preferred <= minimum
            ? 1
            : Math.Clamp((_availableWidth - minimum) / (preferred - minimum), 0, 1);
        _extraTitleWidth = Math.Max(0, _availableWidth - preferred);

        foreach (var property in new[]
                 {
                     nameof(ArtworkWidth), nameof(TitleWidth), nameof(AuthorWidth),
                     nameof(ReleaseDateWidth), nameof(MapsWidth), nameof(RatingWidth),
                     nameof(DownloadedWidth), nameof(SourcePortWidth), nameof(PlaytimeWidth),
                     nameof(FinishedWidth), nameof(FavoritesWidth),
                 })
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }
    }
}
