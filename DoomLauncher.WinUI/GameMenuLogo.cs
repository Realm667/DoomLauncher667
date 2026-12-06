using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SharpCompress.Common;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingGraphics = System.Drawing.Graphics;

namespace DoomLauncher.WinUI;

public sealed class GameMenuLogo : Grid
{
    public static readonly DependencyProperty GameProperty = DependencyProperty.Register(
        nameof(Game), typeof(IwadLibraryStatistic), typeof(GameMenuLogo), new PropertyMetadata(null, OnSourceChanged));
    public static readonly DependencyProperty UseOriginalProperty = DependencyProperty.Register(
        nameof(UseOriginal), typeof(bool), typeof(GameMenuLogo), new PropertyMetadata(false, OnSourceChanged));

    private readonly Image _image = new() { Height = 44, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
    private IwadLibraryStatistic? _displayedGame;
    private int _revision;

    public GameMenuLogo()
    {
        Children.Add(_image);
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Visibility = Visibility.Collapsed;
        Loaded += (_, _) => UpdateImage();
        Unloaded += (_, _) => _revision++;
    }

    public IwadLibraryStatistic? Game
    {
        get => (IwadLibraryStatistic?)GetValue(GameProperty);
        set => SetValue(GameProperty, value);
    }

    public bool UseOriginal
    {
        get => (bool)GetValue(UseOriginalProperty);
        set => SetValue(UseOriginalProperty, value);
    }

    private static void OnSourceChanged(DependencyObject target, DependencyPropertyChangedEventArgs args) =>
        ((GameMenuLogo)target).UpdateImage();

    private async void UpdateImage()
    {
        if (!IsLoaded) return;
        var revision = ++_revision;
        var game = Game;
        if (game != _displayedGame)
        {
            Visibility = Visibility.Collapsed;
            _image.Source = null;
            _displayedGame = null;
        }
        if (game?.ArchivePath is null) return;

        try
        {
            var pair = await GameMenuLogoAssets.GetAsync(game.ArchivePath, game.PayloadName);
            if (pair is null || revision != _revision || !IsLoaded) return;

            using var png = new MemoryStream(UseOriginal ? pair.Original : pair.Stylized, writable: false);
            using var stream = png.AsRandomAccessStream();
            var image = new BitmapImage();
            await image.SetSourceAsync(stream);
            if (revision != _revision || !IsLoaded) return;
            _image.Source = image;
            _displayedGame = game;
            Visibility = Visibility.Visible;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or ArchiveException or System.Runtime.InteropServices.ExternalException)
        {
            System.Diagnostics.Trace.TraceWarning("Game menu logo could not be loaded: {0}", error.Message);
        }
    }
}

internal static class GameMenuLogoAssets
{
    internal sealed record Artwork(byte[] Original, byte[] Stylized);
    private readonly record struct Source(string Path, string? Payload, long Size, DateTime Modified);
    private static readonly ConcurrentDictionary<Source, Lazy<Task<Artwork?>>> Cache = new();
    private static readonly SemaphoreSlim AssetReaders = new(2);

    internal static Task<Artwork?> GetAsync(string path, string? payload) => Task.Run(async () =>
    {
        var file = new FileInfo(path);
        if (!file.Exists) return null;
        var source = new Source(file.FullName, payload, file.Length, file.LastWriteTimeUtc);
        var read = Cache.GetOrAdd(source, key => new Lazy<Task<Artwork?>>(() => ReadAsync(key)));
        try { return await read.Value; }
        catch { Cache.TryRemove(source, out _); throw; }
    });

    private static async Task<Artwork?> ReadAsync(Source source)
    {
        await AssetReaders.WaitAsync();
        try
        {
            var original = await TitlePicExtractor.TryExtractMenuLogoAsync(source.Path, source.Payload, CancellationToken.None);
            if (original is null) return null;

            using var input = new MemoryStream(original, writable: false);
            using var logo = new DrawingBitmap(input);
            var scale = Math.Min(360d / logo.Width, 144d / logo.Height);
            using var styled = new DrawingBitmap(Math.Max(1, (int)Math.Round(logo.Width * scale)),
                Math.Max(1, (int)Math.Round(logo.Height * scale)), PixelFormat.Format32bppArgb);
            using (var graphics = DrawingGraphics.FromImage(styled))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(logo, 0, 0, styled.Width, styled.Height);
            }
            for (var y = 0; y < styled.Height; y++)
                for (var x = 0; x < styled.Width; x++)
                    styled.SetPixel(x, y, AchievementArtworkAssets.AdjustColor(styled.GetPixel(x, y), 0.72));

            using var output = new MemoryStream();
            styled.Save(output, ImageFormat.Png);
            return new Artwork(original, output.ToArray());
        }
        finally
        {
            AssetReaders.Release();
        }
    }
}
