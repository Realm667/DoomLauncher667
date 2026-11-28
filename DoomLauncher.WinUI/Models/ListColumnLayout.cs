using System.ComponentModel;
using System.Runtime.CompilerServices;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;

namespace DoomLauncher.WinUI.Models;

public sealed class ListColumnLayout : INotifyPropertyChanged
{
    private static readonly IReadOnlyList<string> LibraryColumns = UserLibraryState.DefaultVisibleColumns
        .Where(column => column != "Downloaded").ToArray();
    private readonly HashSet<string> _visible = new(
        UserLibraryState.DefaultVisibleColumns,
        StringComparer.OrdinalIgnoreCase);

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IncludeDownloaded { get; set; } = true;
    public IReadOnlyList<string> AvailableColumns => IncludeDownloaded
        ? UserLibraryState.DefaultVisibleColumns : LibraryColumns;

    public GridLength ArtworkWidth => Width("Artwork", 72);
    private double _availableWidth;
    public GridLength TitleWidth => Width("Title", Math.Max(280, _availableWidth - OtherColumnsWidth));
    private double OtherColumnsWidth => new[] { ArtworkWidth, AuthorWidth, ReleaseDateWidth, MapsWidth,
        RatingWidth, DownloadedWidth, SourcePortWidth, PlaytimeWidth, FinishedWidth, FavoritesWidth }.Sum(value => value.Value);
    public void SetAvailableWidth(double width)
    {
        if (Math.Abs(_availableWidth - width) < 1) return;
        _availableWidth = width;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TitleWidth)));
    }
    public GridLength AuthorWidth => Width("Author", 160);
    public GridLength ReleaseDateWidth => Width("ReleaseDate", 132);
    public GridLength MapsWidth => Width("Maps", 80);
    public GridLength RatingWidth => Width("Rating", 90);
    public GridLength DownloadedWidth => IncludeDownloaded ? Width("Downloaded", 120) : new GridLength(0);
    public GridLength SourcePortWidth => Width("SourcePort", 140);
    public GridLength PlaytimeWidth => Width("Playtime", 110);
    public GridLength FinishedWidth => Width("Finished", 90);
    public GridLength FavoritesWidth => Width("Favorites", 90);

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

    private GridLength Width(string column, double width) =>
        _visible.Contains(column) ? new GridLength(width) : new GridLength(0);

    private void NotifyAll()
    {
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
