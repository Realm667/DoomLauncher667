using System.ComponentModel;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI.Models;

public sealed class RepositoryPackageOption : INotifyPropertyChanged
{
    private string _status = string.Empty;
    private int _installedCount;
    private BitmapImage _artwork;

    internal RepositoryPackageOption(DiscoverCollection package, string title, BitmapImage artwork)
    {
        Package = package;
        Title = title;
        _artwork = artwork;
    }

    internal DiscoverCollection Package { get; }
    public string Title { get; }
    public BitmapImage Artwork
    {
        get => _artwork;
        internal set
        {
            _artwork = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Artwork)));
        }
    }

    public string Status => _status;
    public int InstalledCount => _installedCount;
    public bool IsFullyInstalled => InstalledCount > 0 && InstalledCount == Package.Entries.Length;
    public Visibility InstalledMarkerVisibility => IsFullyInstalled ? Visibility.Visible : Visibility.Collapsed;

    internal void UpdateInstalledCount(int count, UiLocalization localization)
    {
        var total = Package.Entries.Length;
        var status = localization.Format("PackageFilesLocal", count, total);
        if (_status != status)
        {
            _status = status;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        }
        if (_installedCount != count)
        {
            var wasFullyInstalled = IsFullyInstalled;
            _installedCount = count;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(InstalledCount)));
            if (wasFullyInstalled != IsFullyInstalled)
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(InstalledMarkerVisibility)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => Title;
}
