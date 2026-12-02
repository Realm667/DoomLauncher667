using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI.Models;

public sealed record ScreenshotDeletionChoice(int? FileId, Uri Uri, string Label)
{
    public BitmapImage Thumbnail => new() { DecodePixelWidth = 160, UriSource = Uri };

    public override string ToString() => Label;
}
