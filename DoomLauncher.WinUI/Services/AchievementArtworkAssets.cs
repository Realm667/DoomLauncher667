using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingColor = System.Drawing.Color;

namespace DoomLauncher.WinUI.Services;

internal static class AchievementArtworkAssets
{
    public const string ExitSign = "exit1";
    public const string DefeatedEnemy = "sswvv0";
    public const string PickupFlask = "bon1a0";
    public const string SecretEye = "pinsb0";
    public const string ArmoredTrooper = "playe1";
    public const string TeleportFog = "tfogb0";
    public const string SkullBook = "artipwbk";
    public const string MapMonitor = "pmapa0";
    public const string AccessCard = "ykeya0";
    public const string Hourglass = "artifbmb";
    public const string Centurion = "stfevl0";
    public const string HornedCyclops = "heada1";
    public const string SkullOrb = "megab0";
    public const string ThemeExplorer = "theme-explorer";

    private const int ImageSize = 144;
    private const int SpriteArea = 132;
    private const double HighlightLevel = 0.72;
    private static readonly string[] SpriteNames =
    [
        ExitSign, DefeatedEnemy, PickupFlask, SecretEye, ArmoredTrooper, TeleportFog, SkullBook,
        MapMonitor, AccessCard, Hourglass, Centurion, HornedCyclops, SkullOrb, ThemeExplorer,
    ];
    private static readonly Dictionary<string, BitmapImage> HiRes = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, WriteableBitmap?> Originals = new(StringComparer.Ordinal);

    public static bool OriginalsAvailable => SpriteNames.Any(HasOriginal);
    internal static bool HasOriginal(string name) => name == ThemeExplorer || File.Exists(OriginalPath(name));

    public static ImageSource? GetImage(string? artwork, bool useOriginal)
    {
        if (artwork is null || !SpriteNames.Contains(artwork, StringComparer.Ordinal))
            return null;

        if (useOriginal)
        {
            if (!Originals.TryGetValue(artwork, out var sprite))
            {
                sprite = LoadOriginal(artwork);
                Originals.Add(artwork, sprite);
            }
            if (sprite is not null)
                return sprite;
        }

        if (!HiRes.TryGetValue(artwork, out var image))
        {
            image = new BitmapImage(new Uri($"ms-appx:///Assets/Achievements/HiRes/{artwork}.png"));
            HiRes.Add(artwork, image);
        }
        return image;
    }

    private static string OriginalPath(string name)
    {
        var artwork = Path.Combine(PortableInstallation.Root, "Data", "AchievementArtwork", "Originals", name + ".png");
        if (File.Exists(artwork)) return artwork;
        var local = Path.Combine(PortableInstallation.ProgramDirectory, "Assets", "Achievements", "Originals", name + ".png");
        return File.Exists(local) ? local : Path.Combine(AppContext.BaseDirectory, "Assets", "Achievements", "Originals", name + ".png");
    }

    private static WriteableBitmap? LoadOriginal(string name)
    {
        var path = OriginalPath(name);
        try
        {
            using var source = File.Exists(path) ? File.OpenRead(path)
                : name == ThemeExplorer ? typeof(AchievementArtworkAssets).Assembly.GetManifestResourceStream(
                    "DoomLauncher667.ThemeExplorerOriginal.png") : null;
            if (source is null) return null;
            using var sprite = new DrawingBitmap(source);
            if (sprite.Width > 256 || sprite.Height > 256)
                return null;

            var colors = new DrawingColor[sprite.Width * sprite.Height];
            var levels = new List<double>(colors.Length);
            for (var y = 0; y < sprite.Height; y++)
            {
                for (var x = 0; x < sprite.Width; x++)
                {
                    var color = sprite.GetPixel(x, y);
                    colors[y * sprite.Width + x] = color;
                    if (color.A >= 128)
                        levels.Add(Brightness(color));
                }
            }
            levels.Sort();
            var highlight = levels.Count == 0 ? HighlightLevel : levels[(int)((levels.Count - 1) * 0.95)];
            for (var index = 0; index < colors.Length; index++)
                colors[index] = AdjustColor(colors[index], highlight);

            var scale = SpriteArea / (double)Math.Max(sprite.Width, sprite.Height);
            var width = Math.Max(1, (int)Math.Round(sprite.Width * scale));
            var height = Math.Max(1, (int)Math.Round(sprite.Height * scale));
            var left = (ImageSize - width) / 2;
            var top = (ImageSize - height) / 2;
            var pixels = new byte[ImageSize * ImageSize * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var color = colors[(y * sprite.Height / height) * sprite.Width + x * sprite.Width / width];
                    var offset = ((top + y) * ImageSize + left + x) * 4;
                    pixels[offset] = (byte)((color.B * color.A + 127) / 255);
                    pixels[offset + 1] = (byte)((color.G * color.A + 127) / 255);
                    pixels[offset + 2] = (byte)((color.R * color.A + 127) / 255);
                    pixels[offset + 3] = color.A;
                }
            }

            var image = new WriteableBitmap(ImageSize, ImageSize);
            using var buffer = image.PixelBuffer.AsStream();
            buffer.Write(pixels);
            image.Invalidate();
            return image;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        {
            System.Diagnostics.Trace.TraceWarning("Achievement sprite {0}: {1}", Path.GetFileName(path), error.Message);
            return null;
        }
    }

    private static double Brightness(DrawingColor color) =>
        (0.55 * (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B)
            + 0.45 * Math.Max(color.R, Math.Max(color.G, color.B))) / 255;

    internal static DrawingColor AdjustColor(DrawingColor source, double highlight)
    {
        var maximum = Math.Max(source.R, Math.Max(source.G, source.B));
        var minimum = Math.Min(source.R, Math.Min(source.G, source.B));
        var brightness = Brightness(source);
        // Bring up weak highlights without lifting black or clipping pixels above the selected level.
        if (highlight is > 0 and < HighlightLevel)
        {
            brightness = brightness <= highlight ? brightness * (HighlightLevel / highlight)
                : HighlightLevel + (brightness - highlight) * ((1 - HighlightLevel) / (1 - highlight));
        }
        var tone = brightness * brightness * (3 - 2 * brightness);
        var accent = 0.18 + 0.82 * Math.Clamp((maximum - minimum) / 150.0, 0, 1);
        int Channel(double steel, double teal) =>
            (int)Math.Round(steel + (teal - steel) * accent);

        return DrawingColor.FromArgb(source.A,
            Channel(15 + 217 * tone, 4 + 61 * tone),
            Channel(23 + 220 * tone, 26 + 225 * tone),
            Channel(30 + 220 * tone, 34 + 210 * tone));
    }
}
