using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;

namespace DoomLauncher.WinUI.Models;

public sealed class ListDensityLayout : INotifyPropertyChanged
{
    private double _rowMinHeight = 76;
    private double _artworkWidth = 64;
    private double _artworkHeight = 48;
    private Thickness _libraryRowPadding = RowPadding(8);

    public double RowMinHeight
    {
        get => _rowMinHeight;
        private set => Set(ref _rowMinHeight, value);
    }

    public double ArtworkWidth
    {
        get => _artworkWidth;
        private set => Set(ref _artworkWidth, value);
    }

    public double ArtworkHeight
    {
        get => _artworkHeight;
        private set => Set(ref _artworkHeight, value);
    }

    public Thickness LibraryRowPadding
    {
        get => _libraryRowPadding;
        private set
        {
            if (_libraryRowPadding == value) return;
            Set(ref _libraryRowPadding, value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VersionTreeMargin)));
        }
    }

    public Thickness VersionTreeMargin => new(14, -LibraryRowPadding.Top, 0, -LibraryRowPadding.Bottom);

    public void Apply(string density)
    {
        var ultraCompact = string.Equals(
            density,
            "UltraCompact",
            StringComparison.OrdinalIgnoreCase);
        var compact = string.Equals(
            density,
            "Compact",
            StringComparison.OrdinalIgnoreCase)
            || ultraCompact;
        RowMinHeight = ultraCompact ? 42 : compact ? 54 : 76;
        ArtworkWidth = ultraCompact ? 36 : compact ? 48 : 64;
        ArtworkHeight = ultraCompact ? 27 : compact ? 36 : 48;
        LibraryRowPadding = RowPadding(ultraCompact ? 1 : compact ? 3 : 8);
    }

    private static Thickness RowPadding(double vertical)
    {
        var horizontal = TableColumns.HorizontalPadding;
        return new Thickness(horizontal.Left, vertical, horizontal.Right, vertical);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
