using DoomLauncher.WinUI.ViewModels;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace DoomLauncher.WinUI;

public sealed class SidebarScreenshotEventArgs(int gameFileId, string title, Uri uri, bool isMapPreview) : EventArgs
{
    public int GameFileId { get; } = gameFileId;
    public string Title { get; } = title;
    public Uri Uri { get; } = uri;
    public bool IsMapPreview { get; } = isMapPreview;
}

public sealed partial class GameDetailsPane : UserControl
{
    private readonly MenuFlyout _screenshotMenu = new();
    private readonly MenuFlyoutItem _deleteScreenshot = new() { Icon = new FontIcon { Glyph = "\uE74D" } };
    private readonly MenuFlyoutItem _deleteScreenshots = new() { Icon = new FontIcon { Glyph = "\uE74D" } };
    private bool _choosingLaunchDefinition;
    private UiText Strings => DataContext as UiText ?? ((App)Application.Current).Localization.Text;

    public static readonly DependencyProperty ViewModelProperty =
        DependencyProperty.Register(
            nameof(ViewModel),
            typeof(MainViewModel),
            typeof(GameDetailsPane),
            new PropertyMetadata(null));

    public GameDetailsPane()
    {
        _screenshotMenu.Items.Add(_deleteScreenshot);
        _screenshotMenu.Items.Add(_deleteScreenshots);
        _screenshotMenu.Opening += ScreenshotMenu_Opening;
        _deleteScreenshot.Click += DeleteScreenshot_Click;
        _deleteScreenshots.Click += DeleteScreenshots_Click;
        InitializeComponent();
        FooterAddModButton.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => UpdatePrimaryLaunchSplit());
        UpdatePrimaryLaunchSplit();
        SizeChanged += (_, _) =>
        {
            LaunchOptionsContent.Width = Math.Clamp((XamlRoot?.Size.Width ?? 420) - 80, 220, 340);
        };
    }

    private void UpdatePrimaryLaunchSplit()
    {
        var split = FooterAddModButton.Visibility == Visibility.Visible;
        Grid.SetColumnSpan(PrimaryPlayButton, split ? 1 : 2);
        PrimaryPlayButton.SetBinding(Control.CornerRadiusProperty, new Binding
        {
            Source = ThemeManager.Appearance,
            Path = new PropertyPath(nameof(LauncherThemeAppearance.SquareCorners)),
            Converter = (IValueConverter)Application.Current.Resources["DoomThemeCornerRadiusConverter"],
            ConverterParameter = split ? "6,0,0,6" : "6",
        });
    }

    public MainViewModel? ViewModel
    {
        get => (MainViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private void Artwork_ImageFailed(object sender, ExceptionRoutedEventArgs args)
    {
        if (sender is not ArtworkViewport image) return;
        const string fallback = "ms-appx:///Assets/Library/grayscale/doom2.png";
        if (!image.ShowFallback(new Uri(fallback))) return;
        ToolTipService.SetToolTip(image, Strings["ArtworkUnavailable"]);
    }

    public event RoutedEventHandler? PlayRequested;
    public event RoutedEventHandler? AddModRequested;
    public event RoutedEventHandler? LaunchOptionsRequested;
    public event RoutedEventHandler? LaunchWithOptionsRequested;
    public event RoutedEventHandler? FavoriteRequested;
    public event RoutedEventHandler? TrashRequested;
    public event RoutedEventHandler? FinishedRequested;
    public event RoutedEventHandler? EditRequested;
    public event RoutedEventHandler? UpdateModRequested;
    public event RoutedEventHandler? RescrapeRequested;
    public event RoutedEventHandler? ManageCollectionsRequested;
    public event RoutedEventHandler? ReadMoreRequested;
    public event RoutedEventHandler? QueueRequested;
    public event RoutedEventHandler? MapsRequested;
    public event RoutedEventHandler? MapCaptureRequested;
    public event RoutedEventHandler? SavesRequested;
    public event RoutedEventHandler? HistoryRequested;
    public event EventHandler<SidebarScreenshotEventArgs>? ScreenshotOpenRequested;
    public event EventHandler<SidebarScreenshotEventArgs>? ScreenshotDeleteRequested;
    public event EventHandler<SidebarScreenshotEventArgs>? ScreenshotBatchDeleteRequested;

    private SidebarScreenshotEventArgs? GetCurrentScreenshot()
    {
        var game = ViewModel?.SelectedGame;
        if (game is null || game.ScreenshotActionsVisibility != Visibility.Visible
            || game.CurrentImage.UriSource is not { IsFile: true } uri)
            return null;
        return new(game.GameFileId, game.Title, uri, game.CurrentImageIsMapPreview);
    }

    private void OpenScreenshot_Click(object sender, RoutedEventArgs args)
    {
        if (GetCurrentScreenshot() is { } screenshot)
            ScreenshotOpenRequested?.Invoke(this, screenshot);
    }

    private MenuFlyout? GetScreenshotMenu(bool canDelete) => canDelete ? _screenshotMenu : null;

    private void ScreenshotMenu_Opening(object? sender, object args)
    {
        _deleteScreenshot.Text = Strings["DeleteScreenshot"];
        _deleteScreenshot.Tag = ViewModel?.SelectedGame.CanDeleteCurrentScreenshot == true ? GetCurrentScreenshot() : null;
        _deleteScreenshot.IsEnabled = _deleteScreenshot.Tag is not null;
        _deleteScreenshots.Text = Strings["DeleteMultipleScreenshots"];
        _deleteScreenshots.Tag = ViewModel?.SelectedGame.SidebarScreenshotCount > 1 ? _deleteScreenshot.Tag : null;
        _deleteScreenshots.IsEnabled = _deleteScreenshots.Tag is not null;
    }

    private void DeleteScreenshot_Click(object sender, RoutedEventArgs args)
    {
        if (sender is MenuFlyoutItem { Tag: SidebarScreenshotEventArgs screenshot })
            ScreenshotDeleteRequested?.Invoke(this, screenshot);
    }

    private void DeleteScreenshots_Click(object sender, RoutedEventArgs args)
    {
        if (sender is MenuFlyoutItem { Tag: SidebarScreenshotEventArgs screenshot })
            ScreenshotBatchDeleteRequested?.Invoke(this, screenshot);
    }

    private async void PersonalRating_Changed(RatingControl sender, object args)
    {
        if (ViewModel is null || ViewModel.SelectedGame.IsPlaceholder) return;
        int? value = sender.Value < 1 ? null : Math.Clamp((int)sender.Value, 1, 5);
        if (ViewModel.SelectedPersonalData.Rating == value) return;
        try { await ViewModel.SetPersonalRatingAsync(ViewModel.SelectedGame.GameFileId, value); }
        catch (Exception error)
        {
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Doom Launcher 667", Content = error.Message,
                CloseButtonText = Strings["Close"], RequestedTheme = ActualTheme };
            await dialog.ShowAsync();
        }
    }
    private void QueueButton_Click(object sender, RoutedEventArgs args) => QueueRequested?.Invoke(this, args);
    private void UpdateModButton_Click(object sender, RoutedEventArgs args) => UpdateModRequested?.Invoke(this, args);
    private void MapsButton_Click(object sender, RoutedEventArgs args) => MapsRequested?.Invoke(this, args);
    private void MapCaptureButton_Click(object sender, RoutedEventArgs args) => MapCaptureRequested?.Invoke(this, args);
    private void SavesButton_Click(object sender, RoutedEventArgs args) => SavesRequested?.Invoke(this, args);
    private void HistoryButton_Click(object sender, RoutedEventArgs args) => HistoryRequested?.Invoke(this, args);

    public void CloseLaunchOptions() => LaunchOptionsFlyout.Hide();

    private async void ChooseLaunchDefinition_Click(object sender, RoutedEventArgs args)
    {
        if (_choosingLaunchDefinition || ViewModel is not { } viewModel || viewModel.SelectedGame.IsPlaceholder)
            return;

        var editGame = ReferenceEquals(sender, IwadButton);
        var title = editGame ? Strings.Iwad : Strings.SourcePort;
        var gameId = viewModel.SelectedGame.GameFileId;
        var button = (Button)sender;
        _choosingLaunchDefinition = true;
        button.IsEnabled = false;
        try
        {
            var (choices, assigned) = await viewModel.LoadSidebarLaunchChoicesAsync(gameId, editGame);
            if (viewModel.SelectedGame.GameFileId != gameId || XamlRoot is not { } root)
                return;

            var choiceBox = new ComboBox
            {
                ItemsSource = choices,
                DisplayMemberPath = nameof(LaunchOptionChoice.Name),
                SelectedItem = choices.FirstOrDefault(choice => choice.Id == assigned) ?? choices.FirstOrDefault(),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(choiceBox, title);
            var dialog = new ContentDialog
            {
                XamlRoot = root, Title = title, Content = choiceBox, RequestedTheme = ActualTheme,
                PrimaryButtonText = Strings["Save"], CloseButtonText = Strings["Cancel"],
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary
                && choiceBox.SelectedItem is LaunchOptionChoice choice && choice.Id != assigned)
                await viewModel.SaveSidebarLaunchChoiceAsync(gameId, editGame, choice.Id);
        }
        catch (Exception exception)
        {
            if (XamlRoot is { } root)
            {
                var dialog = new ContentDialog { XamlRoot = root, Title = title, Content = exception.Message,
                    CloseButtonText = Strings["Close"], RequestedTheme = ActualTheme };
                await dialog.ShowAsync();
            }
        }
        finally
        {
            _choosingLaunchDefinition = false;
            button.IsEnabled = true;
        }
    }

    private async void SaveLaunchChoices_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel is null) return;
        var button = (Button)sender; button.IsEnabled = false;
        try { await ViewModel.SaveLaunchDefinitionsAsync(); LaunchOptionsFlyout.Hide(); }
        catch (Exception error)
        {
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Doom Launcher 667", Content = error.Message,
                CloseButtonText = Strings["Close"], RequestedTheme = ActualTheme };
            await dialog.ShowAsync();
        }
        finally { button.IsEnabled = true; }
    }

    private void PreviousImageButton_Click(
        object sender,
        RoutedEventArgs args) =>
        ViewModel?.SelectedGame.ShowPreviousImage();

    private void NextImageButton_Click(
        object sender,
        RoutedEventArgs args) =>
        ViewModel?.SelectedGame.ShowNextImage();

    private void PlayButton_Click(object sender, RoutedEventArgs args) =>
        PlayRequested?.Invoke(this, args);

    private void AddModButton_Click(object sender, RoutedEventArgs args) =>
        AddModRequested?.Invoke(this, args);

    private void LaunchOptionsButton_Click(
        object sender,
        RoutedEventArgs args) =>
        LaunchOptionsRequested?.Invoke(this, args);

    private void LaunchWithOptionsButton_Click(
        object sender,
        RoutedEventArgs args) =>
        LaunchWithOptionsRequested?.Invoke(this, args);

    private void FavoriteButton_Click(object sender, RoutedEventArgs args) =>
        FavoriteRequested?.Invoke(this, args);

    private void TrashButton_Click(object sender, RoutedEventArgs args) =>
        TrashRequested?.Invoke(this, args);

    private void FinishedButton_Click(object sender, RoutedEventArgs args) =>
        FinishedRequested?.Invoke(this, args);

    private void EditButton_Click(object sender, RoutedEventArgs args) =>
        EditRequested?.Invoke(this, args);

    private void RescrapeIdGamesButton_Click(
        object sender,
        RoutedEventArgs args) =>
        RescrapeRequested?.Invoke(this, args);

    private void ManageCollectionsButton_Click(
        object sender,
        RoutedEventArgs args) =>
        ManageCollectionsRequested?.Invoke(this, args);

    private void ReadMoreButton_Click(object sender, RoutedEventArgs args) =>
        ReadMoreRequested?.Invoke(this, args);

    private void Description_IsTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args) =>
        ReadMoreButton.Visibility = sender.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;

}
