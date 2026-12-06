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
            ["GeneratedOn"] = (108, 86),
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
    private static readonly IReadOnlyList<string> GeneratedColumns = ["Artwork", "Title", "GeneratedOn", "Maps", "SourcePort"];
    private readonly HashSet<string> _visible = new(
        UserLibraryState.DefaultVisibleColumns,
        StringComparer.OrdinalIgnoreCase);

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IncludeDownloaded { get; set; } = true;
    public bool IsGenerated { get; set; }
    public IReadOnlyList<string> AvailableColumns => IsGenerated ? GeneratedColumns : IncludeDownloaded
        ? UserLibraryState.DefaultVisibleColumns : LibraryColumns;

    private double _availableWidth;
    private double _fitRatio = 1;
    private double _extraTitleWidth;
    private IReadOnlyList<GridLength>? _widths;

    internal IReadOnlyList<GridLength> GetWidths() => _widths ??= AvailableColumns.Select(Width).ToArray();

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

    private bool IsVisible(string column)
    {
        if (!IsGenerated) return _visible.Contains(column);
        return _availableWidth <= 0 || (column switch
        {
            "GeneratedOn" => _availableWidth >= 484,
            "SourcePort" => _availableWidth >= 398,
            "Artwork" => _availableWidth >= 294,
            _ => true,
        });
    }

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
        var visible = AvailableColumns.Where(IsVisible).Select(column => ColumnWidths[column]).ToArray();
        var preferred = visible.Sum(size => size.Preferred);
        var minimum = visible.Sum(size => size.Minimum);
        _fitRatio = _availableWidth <= 0 || preferred <= minimum
            ? 1
            : Math.Clamp((_availableWidth - minimum) / (preferred - minimum), 0, 1);
        _extraTitleWidth = Math.Max(0, _availableWidth - preferred);
        _widths = null;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}
