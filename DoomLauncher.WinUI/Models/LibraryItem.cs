using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;

namespace DoomLauncher.WinUI.Models;

public sealed partial class LibraryItem : INotifyPropertyChanged
{
    private static readonly ConcurrentDictionary<string, WeakReference<BitmapImage>> ArtworkCache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly string _artworkPath =
        "ms-appx:///Assets/Library/grayscale/doom2.png";
    private readonly string _detailArtworkPath =
        "ms-appx:///Assets/Library/grayscale/doom2.png";
    private BitmapImage? _artwork;
    private BitmapImage? _detailArtwork;
    private IReadOnlyList<string>? _gameImages;
    private IReadOnlyList<string> _mapPreviewPaths = [];
    private int _currentImageIndex;
    private bool _isFavorite;
    private bool _isFinished;
    private readonly UiLocalization? _localization;
    private readonly bool _usesDoomPixelAspect;
    private readonly LibraryCatalogEntry? _entry;

    public static LibraryItem Empty { get; } = new();
    public LibraryItem Self => this;

    public static void ClearArtworkCache() => ArtworkCache.Clear();

    public LibraryItem(
        LibraryCatalogEntry entry,
        UiLocalization localization,
        bool isFinished = false,
        bool isFavorite = false,
        bool isVersionHeader = false)
    {
        _localization = localization;
        _entry = entry;
        GameFileId = entry.GameFileId;
        FileName = entry.FileName;
        Title = entry.Category == "IWAD"
            ? IwadVersionDetector.DisplayTitle(entry.Title, groupHeader: isVersionHeader)
            : entry.Title;
        Version = entry.Version;
        Edition = entry.Edition;
        VersionGroupKey = entry.VersionGroup;
        ReleaseOrder = entry.ReleaseOrder;
        Subtitle = entry.Author;
        Author = entry.Author;
        Category = entry.Category;
        Year = entry.Year;
        ReleaseDate = entry.ReleaseDate;
        Maps = entry.Maps;
        Rating = entry.Rating;
        Downloaded = entry.Downloaded;
        Description = entry.Description;
        DescriptionPreview = CreateDescriptionPreview(entry.Description);
        SourcePort = entry.SourcePort;
        (SourcePortDisplayName, SourcePortDefaultSuffix) = SplitDefaultChoice(SourcePort, localization);
        Iwad = entry.Iwad;
        (IwadDisplayName, IwadDefaultSuffix) = SplitDefaultChoice(Iwad, localization);
        BaseIwadFileName = entry.BaseIwadFileName;
        Playtime = entry.Playtime;
        LastPlayed = entry.LastPlayed;
        MinutesPlayed = entry.MinutesPlayed;
        LastPlayedAt = entry.LastPlayedAt;
        ReleaseDateAt = entry.ReleaseDateAt;
        DownloadedAt = entry.DownloadedAt;
        MapCount = entry.MapCount;
        RatingValue = entry.RatingValue;
        IdGamesId = entry.IdGamesId;
        IsDownloaded = entry.IsDownloaded;
        IsIdGamesDownload = entry.IsIdGamesDownload;
        Tags = entry.Tags;
        TagsText = entry.Tags.Count == 0
            ? localization.Get("NoCollection")
            : string.Join(" · ", entry.Tags);
        IsTotalConversion =
            entry.Title.Contains("total conversion", StringComparison.OrdinalIgnoreCase)
            || entry.Description.Contains("total conversion", StringComparison.OrdinalIgnoreCase)
            || entry.Tags.Any(tag =>
                tag.Contains("total conversion", StringComparison.OrdinalIgnoreCase));
        Meta = $"{CategoryLabel} · {entry.Year}";
        _artworkPath = entry.ArtworkPath;
        _detailArtworkPath = entry.DetailArtworkPath;
        DetailArtworkIsScreenshot = entry.DetailArtworkIsScreenshot;
        _usesDoomPixelAspect = entry.UsesDoomPixelAspect;
        ScreenshotPaths = entry.ScreenshotPaths;
        _isFinished = isFinished || entry.IsFinished;
        _isFavorite = isFavorite;
    }

    private LibraryItem()
    {
        IsPlaceholder = true;
        Title = "No selection";
        Subtitle = "Doom Launcher";
        Category = "Library";
        Year = "—";
        Meta = "No entries yet";
        Description = "Import a game or mod, or migrate an existing DoomLauncher library.";
        DescriptionPreview = Description;
        SourcePort = "—";
        Iwad = "—";
        Playtime = "—";
        LastPlayed = "—";
    }

    public int GameFileId { get; }
    private PersonalModData? _personal;
    public int? PersonalRating => _personal?.Rating;
    public string PersonalRatingText => PersonalRating is { } rating ? new string('★', rating) + new string('☆', 5 - rating) : "—";
    public void SetPersonalData(PersonalModData data)
    {
        if (_personal?.Rating == data.Rating && _personal?.QueuePosition == data.QueuePosition && _personal?.CompletedMaps.SetEquals(data.CompletedMaps) == true)
        { _personal = data; return; }
        _personal = data; OnPropertyChanged(nameof(PersonalRating)); OnPropertyChanged(nameof(PersonalRatingText));
        OnPropertyChanged(nameof(HomeCardMetadata));
    }
    public string FullEntryText => string.Join(Environment.NewLine,
        new[] { Title, DisplayVersion, Author, FileName }.Where(value => !string.IsNullOrWhiteSpace(value)));
    public string FavoriteAccessibleName => $"{_localization?.Get("Favorites")} · {Title}";
    public string FinishedAccessibleName => $"{_localization?.Get("Finished")} · {Title}";
    public string FileName { get; } = string.Empty;
    public string Title { get; }
    public string Version { get; } = string.Empty;
    private bool _showIwadVersion;
    public string Edition { get; } = string.Empty;
    public string InlineVersion => (_entry?.ModVersionNumber is not null ? DisplayVersion
        : _showIwadVersion ? _listVersionLabel ?? IwadVersionDetector.IdentitySuffix(Title, Edition, Version) : "")
        is { Length: > 0 } suffix ? "  " + suffix : string.Empty;
    public string LibraryTitleToolTip => LibraryListTitle + InlineVersion + VersionGroupSummary + (SelectedVersionLabel.Length > 0 ? " · " + SelectedVersionLabel : "");
    public override string ToString() => LibraryTitleToolTip;
    internal void SetIwadVersionVisible(bool visible)
    {
        if (_showIwadVersion == visible) return;
        _showIwadVersion = visible;
        OnPropertyChanged(nameof(InlineVersion));
        OnPropertyChanged(nameof(LibraryTitleToolTip));
    }
    public string Subtitle { get; }
    public string Author { get; } = string.Empty;
    public string Category { get; }
    public string CategoryLabel => Category == "IWAD" ? _localization?.Get("Iwad") ?? "Game" : Category;
    public string Year { get; }
    public string ReleaseDate { get; } = "—";
    public string Maps { get; } = "—";
    public string Rating { get; } = "—";
    public string Downloaded { get; } = "—";
    public string Meta { get; }
    public string Description { get; }
    public string DetailDescriptionPreview => DatabaseTextSanitizer.SingleLine(Description);
    public string DescriptionPreview { get; } = string.Empty;
    public Visibility HomeDescriptionVisibility =>
        string.IsNullOrWhiteSpace(DescriptionPreview) || Description == _localization?.Get("NoDescription")
            ? Visibility.Collapsed : Visibility.Visible;
    public string SourcePort { get; }
    public string SourcePortDisplayName { get; } = "—";
    public string SourcePortDefaultSuffix { get; } = "";
    public bool NeedsSourcePort => SourcePort == _localization?.Get("NotSet") || SourcePort == "—";
    public bool NeedsIwad => Iwad == _localization?.Get("NotSet") || Iwad == "—";
    public string Iwad { get; }
    public string IwadDisplayName { get; } = "—";
    public string IwadDefaultSuffix { get; } = "";
    public string Playtime { get; }
    public string LastPlayed { get; }
    public int MinutesPlayed { get; }
    public DateTime? LastPlayedAt { get; }
    public DateTime? ReleaseDateAt { get; }
    public DateTime? DownloadedAt { get; }
    private Visibility? _newBadgeVisibility;
    private Visibility CalculateNewBadgeVisibility() => Category == "Mod" && RecentImport.IsNew(DownloadedAt, DateTime.Now)
        ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NewBadgeVisibility => _newBadgeVisibility ??= CalculateNewBadgeVisibility();
    public void RefreshNewBadge()
    {
        var visibility = CalculateNewBadgeVisibility();
        if (_newBadgeVisibility == visibility) return;
        _newBadgeVisibility = visibility;
        OnPropertyChanged(nameof(NewBadgeVisibility));
    }
    public string ImportedOnText => DownloadedAt is { } date
        ? $"{_localization?.Get("ImportedOn")}: {date:g}" : string.Empty;
    public string NewBadgeLabel => _localization?.Get("NewImportBadge") ?? string.Empty;

    public bool Matches(LibraryCatalogEntry entry) => _entry is not null
        && _entry.Tags.SequenceEqual(entry.Tags)
        && _entry.ScreenshotPaths.SequenceEqual(entry.ScreenshotPaths)
        && _entry == entry with { Tags = _entry.Tags, ScreenshotPaths = _entry.ScreenshotPaths };

    public void InvalidateArtwork()
    {
        _artwork = null; _detailArtwork = null; _gameImages = null; _currentImageIndex = 0;
        foreach (var property in new[] { nameof(Artwork), nameof(DetailArtwork),
                     nameof(FeaturedScreenshotOne), nameof(FeaturedScreenshotTwo) })
            OnPropertyChanged(property);
        NotifyImageChanged();
    }
    public int MapCount { get; }
    public string TileMapCount => MapCount > 0 ? MapCount.ToString("N0") : "—";
    public string TileYearLabel => $"{_localization?.Get("ReleaseDate") ?? "Release date"}: {ReleaseDate}";
    public string TileMapsLabel => $"{_localization?.Get("TileLevelCount") ?? "Levels"}: {TileMapCount}";
    public string? BaseIwadFileName { get; }
    public double RatingValue { get; }
    public string HomeCardMetadata
    {
        get
        {
            var parts = new List<string>(3);
            if (ReleaseDateAt.HasValue) parts.Add(ReleaseDate);
            if (MapCount > 0) parts.Add($"{MapCount} {_localization?.Get("Maps")}");
            if (PersonalRating is > 0) parts.Add($"★ {PersonalRating}/5");
            else if (RatingValue > 0) parts.Add($"★ {Rating}");
            return string.Join(" · ", parts);
        }
    }
    public int? IdGamesId { get; }
    public bool IsDownloaded { get; }
    public bool IsIdGamesDownload { get; }
    public bool IsTotalConversion { get; }
    public IReadOnlyList<string> Tags { get; } = [];
    public IReadOnlyList<string> ScreenshotPaths { get; } = [];
    private IReadOnlyList<string>? _featuredScreenshotPaths;
    private IReadOnlyList<string> FeaturedScreenshotPaths => _featuredScreenshotPaths ??= ScreenshotPaths
        .Where(path => !path.Equals(_detailArtworkPath, StringComparison.OrdinalIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
    internal int FeaturedScreenshotCount => FeaturedScreenshotPaths.Count;
    internal BitmapImage? GetFeaturedScreenshot(int index) =>
        index < FeaturedScreenshotCount ? GetArtwork(FeaturedScreenshotPaths[index], 720) : null;
    public BitmapImage? FeaturedScreenshotOne => GetFeaturedScreenshot(0);
    public BitmapImage? FeaturedScreenshotTwo => GetFeaturedScreenshot(1);
    public Visibility FeaturedSecondScreenshotVisibility => FeaturedScreenshotCount > 1 ? Visibility.Visible : Visibility.Collapsed;
    public int FeaturedFirstScreenshotSpan => FeaturedScreenshotCount > 1 ? 1 : 2;
    public string TagsText { get; } = string.Empty;
    public BitmapImage Artwork => _artwork ??= GetArtwork(_artworkPath);
    // A verified 320x200 TITLEPIC already fits in the list bitmap. Share it
    // with the sidebar and hero instead of fetching and decoding it again.
    public BitmapImage DetailArtwork => _detailArtwork ??=
        _usesDoomPixelAspect && _detailArtworkPath == _artworkPath
            ? Artwork : GetArtwork(_detailArtworkPath, 1600);
    public bool DetailArtworkIsScreenshot { get; }
    public bool FeaturedArtworkIsTitle => !DetailArtworkIsScreenshot;
    public bool CorrectTitlePixelAspect => _usesDoomPixelAspect;
    private IReadOnlyList<string> GameImages => _gameImages ??=
        new[] { _detailArtworkPath }
            .Concat(ScreenshotPaths)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    private int ImageCount => GameImages.Count + _mapPreviewPaths.Count;
    internal int SidebarScreenshotCount => ImageCount - (DetailArtworkIsScreenshot ? 0 : 1);
    private string CurrentImagePath => CurrentImageIsMapPreview
        ? _mapPreviewPaths[_currentImageIndex - GameImages.Count]
        : GameImages[_currentImageIndex];
    public BitmapImage CurrentImage => _currentImageIndex == 0 ? DetailArtwork : GetArtwork(CurrentImagePath, 1600);
    public bool CurrentImageIsTitle => _currentImageIndex == 0 && !DetailArtworkIsScreenshot;
    public bool CurrentImageIsMapPreview => _currentImageIndex >= GameImages.Count;
    public bool CanDeleteCurrentScreenshot => !IsPlaceholder && !CurrentImageIsTitle;
    public Visibility ScreenshotActionsVisibility => CanDeleteCurrentScreenshot ? Visibility.Visible : Visibility.Collapsed;
    public bool HasMultipleImages => ImageCount > 1;
    public Visibility SliderVisibility =>
        HasMultipleImages ? Visibility.Visible : Visibility.Collapsed;
    public string ImageCounter => $"{_currentImageIndex + 1} / {ImageCount}";
    public bool IsFinished
    {
        get => _isFinished;
        set
        {
            if (_isFinished == value)
                return;
            _isFinished = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FinishedText));
            OnPropertyChanged(nameof(FinishedBadgeVisibility));
            OnPropertyChanged(nameof(FinishedOpacity));
            OnPropertyChanged(nameof(TableRowOpacity));
        }
    }
    public string FinishedText => _localization?.Get(IsFinished ? "Yes" : "No")
        ?? (IsFinished ? "Yes" : "No");
    public Visibility FinishedBadgeVisibility =>
        IsFinished ? Visibility.Visible : Visibility.Collapsed;
    public double FinishedOpacity => IsFinished ? 0.85 : 1.0;
    private bool _isTrash;
    public bool IsTrash
    {
        get => _isTrash;
        set
        {
            if (_isTrash == value)
                return;
            _isTrash = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TableRowOpacity));
            OnPropertyChanged(nameof(TrashBadgeVisibility));
        }
    }
    public double TableRowOpacity => IsTrash ? 0.25 : FinishedOpacity;
    public Visibility TrashBadgeVisibility => IsTrash ? Visibility.Visible : Visibility.Collapsed;
    public string TrashBadgeLabel => _localization?.Get("Trash") ?? "Trash";
    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value)
                return;
            _isFavorite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FavoriteBadgeVisibility));
        }
    }
    public Visibility FavoriteBadgeVisibility =>
        IsFavorite ? Visibility.Visible : Visibility.Collapsed;
    public bool IsPlaceholder { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void SetMapPreviewPaths(IReadOnlyList<string> paths)
    {
        if (_mapPreviewPaths.SequenceEqual(paths, StringComparer.OrdinalIgnoreCase)) return;
        if (CurrentImageIsMapPreview)
        {
            var current = CurrentImagePath;
            var index = -1;
            for (var candidate = 0; candidate < paths.Count; candidate++)
                if (paths[candidate].Equals(current, StringComparison.OrdinalIgnoreCase)) { index = candidate; break; }
            if (index < 0) index = Math.Min(_currentImageIndex - GameImages.Count, paths.Count - 1);
            _currentImageIndex = GameImages.Count + index;
        }
        _mapPreviewPaths = paths;
        NotifyImageChanged();
    }

    public void ShowPreviousImage()
    {
        if (!HasMultipleImages)
            return;
        _currentImageIndex = (_currentImageIndex - 1 + ImageCount) % ImageCount;
        NotifyImageChanged();
    }

    public void ShowNextImage()
    {
        if (!HasMultipleImages)
            return;
        _currentImageIndex = (_currentImageIndex + 1) % ImageCount;
        NotifyImageChanged();
    }

    private void NotifyImageChanged()
    {
        OnPropertyChanged(nameof(CurrentImage));
        OnPropertyChanged(nameof(CurrentImageIsTitle));
        OnPropertyChanged(nameof(CanDeleteCurrentScreenshot));
        OnPropertyChanged(nameof(ScreenshotActionsVisibility));
        OnPropertyChanged(nameof(SliderVisibility));
        OnPropertyChanged(nameof(ImageCounter));
    }

    private static string CreateDescriptionPreview(string description)
    {
        const int maximumLength = 620;
        var value = description.Trim();
        if (value.Length <= maximumLength)
            return value;
        var cut = value.LastIndexOfAny(
            [' ', '\r', '\n', '\t'],
            maximumLength);
        if (cut < maximumLength / 2)
            cut = maximumLength;
        return value[..cut].TrimEnd() + "…";
    }

    private static (string Name, string Suffix) SplitDefaultChoice(string text, UiLocalization localization)
    {
        var suffix = localization.Format("DefaultLaunchChoice", "").TrimEnd();
        return suffix.Length > 0 && text.EndsWith(suffix, StringComparison.Ordinal)
            ? (text[..^suffix.Length], suffix) : (text, "");
    }

    private static BitmapImage GetArtwork(
        string artworkPath,
        int decodePixelWidth = 512)
    {
        var cacheKey = $"{decodePixelWidth}|{artworkPath}";
        if (ArtworkCache.TryGetValue(cacheKey, out var weakReference)
            && weakReference.TryGetTarget(out var cached))
        {
            return cached;
        }

        var image = new BitmapImage
        {
            CreateOptions = BitmapCreateOptions.IgnoreImageCache,
            DecodePixelWidth = decodePixelWidth,
            UriSource = new Uri(artworkPath),
        };
        ArtworkCache[cacheKey] = new WeakReference<BitmapImage>(image);
        return image;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
