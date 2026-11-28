using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace DoomLauncher.WinUI;

public sealed class ArtworkViewport : Panel
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(BitmapImage), typeof(ArtworkViewport),
        new PropertyMetadata(null, (sender, args) =>
        {
            var viewport = (ArtworkViewport)sender;
            viewport._image.Source = (BitmapImage?)args.NewValue;
            viewport.InvalidateMeasure();
        }));

    public static readonly DependencyProperty FitHeightProperty = DependencyProperty.Register(
        nameof(FitHeight), typeof(bool), typeof(ArtworkViewport),
        new PropertyMetadata(true, OnLayoutChanged));

    public static readonly DependencyProperty CorrectDoomPixelsProperty = DependencyProperty.Register(
        nameof(CorrectDoomPixels), typeof(bool), typeof(ArtworkViewport),
        new PropertyMetadata(false, OnLayoutChanged));

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly RectangleGeometry _clip = new();

    public ArtworkViewport()
    {
        Clip = _clip;
        Children.Add(_image);
        _image.ImageOpened += (_, _) => InvalidateMeasure();
        _image.ImageFailed += (_, args) => ImageFailed?.Invoke(this, args);
    }

    public BitmapImage? Source
    {
        get => (BitmapImage?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public bool FitHeight
    {
        get => (bool)GetValue(FitHeightProperty);
        set => SetValue(FitHeightProperty, value);
    }

    public bool CorrectDoomPixels
    {
        get => (bool)GetValue(CorrectDoomPixelsProperty);
        set => SetValue(CorrectDoomPixelsProperty, value);
    }

    public event ExceptionRoutedEventHandler? ImageFailed;

    protected override Size MeasureOverride(Size availableSize)
    {
        var viewport = new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 0,
            double.IsFinite(availableSize.Height) ? availableSize.Height : 0);
        _image.Measure(ImageSize(viewport));
        return viewport;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _clip.Rect = new Rect(0, 0, finalSize.Width, finalSize.Height);
        var image = ImageSize(finalSize);
        _image.Arrange(new Rect((finalSize.Width - image.Width) / 2,
            (finalSize.Height - image.Height) / 2, image.Width, image.Height));
        return finalSize;
    }

    private Size ImageSize(Size viewport)
    {
        if (Source is not { PixelWidth: > 0, PixelHeight: > 0 } source)
            return viewport;

        // Classic VGA title screens have 320×200 pixels but displayed at 4:3.
        var aspect = FitHeight && CorrectDoomPixels ? 4d / 3 : (double)source.PixelWidth / source.PixelHeight;
        var widthAtFullHeight = viewport.Height * aspect;
        return FitHeight || widthAtFullHeight <= viewport.Width
            ? new Size(widthAtFullHeight, viewport.Height)
            : new Size(viewport.Width, viewport.Width / aspect);
    }

    private static void OnLayoutChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((ArtworkViewport)sender).InvalidateMeasure();
}
