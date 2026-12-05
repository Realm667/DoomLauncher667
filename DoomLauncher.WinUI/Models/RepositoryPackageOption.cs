using System.ComponentModel;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI.Models;

public sealed class RepositoryPackageOption : INotifyPropertyChanged
{
    private string _status = string.Empty;

    internal RepositoryPackageOption(DiscoverCollection package, string title, BitmapImage artwork)
    {
        Package = package;
        Title = title;
        Artwork = artwork;
    }

    internal DiscoverCollection Package { get; }
    public string Title { get; }
    public BitmapImage Artwork { get; }

    public string Status
    {
        get => _status;
        internal set
        {
            if (_status == value) return;
            _status = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => Title;
}
