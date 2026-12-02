using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace DoomLauncher.WinUI;

public sealed class ArtworkViewport : Panel
{
    private const double TitleAspectRatio = 4d / 3;

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(BitmapImage), typeof(ArtworkViewport),
        new PropertyMetadata(null, (sender, args) =>
        {
            ((ArtworkViewport)sender).ChangeSource((BitmapImage?)args.OldValue, (BitmapImage?)args.NewValue);
        }));

    public static readonly DependencyProperty IsTitleArtworkProperty = DependencyProperty.Register(
        nameof(IsTitleArtwork), typeof(bool), typeof(ArtworkViewport),
        new PropertyMetadata(true, OnLayoutChanged));

    public static readonly DependencyProperty CorrectDoomPixelsProperty = DependencyProperty.Register(
        nameof(CorrectDoomPixels), typeof(bool), typeof(ArtworkViewport),
        new PropertyMetadata(false, OnLayoutChanged));

    public static readonly DependencyProperty FitHeightToWidthProperty = DependencyProperty.Register(
        nameof(FitHeightToWidth), typeof(bool), typeof(ArtworkViewport),
        new PropertyMetadata(false, OnLayoutChanged));

    public static readonly DependencyProperty UseFixedFrameProperty = DependencyProperty.Register(
        nameof(UseFixedFrame), typeof(bool), typeof(ArtworkViewport),
        new PropertyMetadata(false, OnLayoutChanged));

    public static readonly DependencyProperty FixedFrameAspectRatioProperty = DependencyProperty.Register(
        nameof(FixedFrameAspectRatio), typeof(double), typeof(ArtworkViewport),
        new PropertyMetadata(TitleAspectRatio, OnLayoutChanged));

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly RectangleGeometry _clip = new();

    public ArtworkViewport()
    {
        Clip = _clip;
        Children.Add(_image);
        _image.ImageOpened += (_, args) =>
        {
            InvalidateMeasure();
            ImageOpened?.Invoke(this, args);
        };
    }

    public BitmapImage? Source
    {
        get => (BitmapImage?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public bool IsTitleArtwork
    {
        get => (bool)GetValue(IsTitleArtworkProperty);
        set => SetValue(IsTitleArtworkProperty, value);
    }

    public bool CorrectDoomPixels
    {
        get => (bool)GetValue(CorrectDoomPixelsProperty);
        set => SetValue(CorrectDoomPixelsProperty, value);
    }

    public bool FitHeightToWidth
    {
        get => (bool)GetValue(FitHeightToWidthProperty);
        set => SetValue(FitHeightToWidthProperty, value);
    }

    public bool UseFixedFrame
    {
        get => (bool)GetValue(UseFixedFrameProperty);
        set => SetValue(UseFixedFrameProperty, value);
    }

    public double FixedFrameAspectRatio
    {
        get => (double)GetValue(FixedFrameAspectRatioProperty);
        set => SetValue(FixedFrameAspectRatioProperty, value);
    }

    private bool CropsToStandardFrame => IsTitleArtwork || UseFixedFrame;

    public event RoutedEventHandler? ImageOpened;
    public event ExceptionRoutedEventHandler? ImageFailed;

    private void ChangeSource(BitmapImage? previous, BitmapImage? image)
    {
        if (previous is not null) previous.ImageFailed -= SourceImageFailed;
        if (image is not null) image.ImageFailed += SourceImageFailed;
        _image.Source = image;
        InvalidateMeasure();
    }

    private void SourceImageFailed(object sender, ExceptionRoutedEventArgs args)
    {
        if (ReferenceEquals(sender, Source)) ImageFailed?.Invoke(this, args);
    }

    internal bool ShowFallback(Uri uri)
    {
        if ((_image.Source as BitmapImage)?.UriSource == uri) return false;
        _image.Source = new BitmapImage(uri);
        InvalidateMeasure();
        return true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : 0;
        if (FitHeightToWidth && width > 0)
        {
            var aspect = !CropsToStandardFrame && _image.Source is BitmapImage { PixelWidth: > 0, PixelHeight: > 0 } source
                ? (double)source.PixelWidth / source.PixelHeight
                : FixedFrameAspectRatio;
            // Round up so the arranged height never introduces a one-pixel side gutter.
            var scale = XamlRoot?.RasterizationScale ?? 1;
            height = Math.Min(Math.Ceiling(width / aspect * scale) / scale, availableSize.Height);
        }
        var viewport = new Size(width, height);
        _image.Measure(ImageSize(FrameSize(viewport)));
        return viewport;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var frame = FrameSize(finalSize);
        _clip.Rect = new Rect((finalSize.Width - frame.Width) / 2,
            (finalSize.Height - frame.Height) / 2, frame.Width, frame.Height);
        var image = ImageSize(frame);
        _image.Arrange(new Rect((finalSize.Width - image.Width) / 2,
            (finalSize.Height - image.Height) / 2, image.Width, image.Height));
        return finalSize;
    }

    private Size FrameSize(Size viewport)
    {
        if (!CropsToStandardFrame)
            return viewport;

        var height = Math.Min(viewport.Height, viewport.Width / FixedFrameAspectRatio);
        return new Size(height * FixedFrameAspectRatio, height);
    }

    private Size ImageSize(Size frame)
    {
        if (_image.Source is not BitmapImage { PixelWidth: > 0, PixelHeight: > 0 } source)
            return frame;

        // Classic VGA title screens have 320×200 pixels but displayed at 4:3.
        var aspect = IsTitleArtwork && CorrectDoomPixels ? TitleAspectRatio : (double)source.PixelWidth / source.PixelHeight;
        var widthAtFullHeight = frame.Height * aspect;
        var scaleToWidth = CropsToStandardFrame ? widthAtFullHeight < frame.Width : widthAtFullHeight > frame.Width;
        return scaleToWidth ? new Size(frame.Width, frame.Width / aspect) : new Size(widthAtFullHeight, frame.Height);
    }

    private static void OnLayoutChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((ArtworkViewport)sender).InvalidateMeasure();
}
