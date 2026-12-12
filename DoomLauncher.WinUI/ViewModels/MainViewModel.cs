using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.Modern.Core.Launch;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI.ViewModels;

public sealed partial class MainViewModel(
    ILibraryCatalog libraryCatalog,
    ILaunchOptionsCatalog launchOptionsCatalog,
    ILaunchService launchService,
    INativeLibraryService nativeLibraryService,
    IIdGamesService idGamesService,
    IUserLibraryStateStore userLibraryStateStore,
    UiLocalization localization,
    LibraryFeatureStore? featureStore = null) : INotifyPropertyChanged
{
    private const int DiscoverPageSize = 20;

    private static readonly Lazy<BitmapImage> GeneratedCollectionArtwork = new(() => new BitmapImage
    {
        DecodePixelWidth = 1024,
        UriSource = new Uri("ms-appx:///Assets/Library/collection_generated.png"),
    });

    private IReadOnlyList<LibraryItem> _catalog = [];
    private LibraryItem _selectedGame = LibraryItem.Empty;
    private LaunchOptionChoice? _selectedSourcePortOption;
    private LaunchOptionChoice? _selectedIwadOption;
    private LaunchValueChoice? _selectedMapOption;
    private LaunchValueChoice? _selectedSkillOption;
    private string _searchText = string.Empty;
    private string _launchStatus = string.Empty;
    private string _launchErrorMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private string _librarySummary = localization.Get("Loading");
    private string _librarySourceName = string.Empty;
    private string? _catalogLanguage;
    private bool _isLoading;
    private bool _isLaunching;
    private bool _isGameRunning;
    private bool _isLaunchOptionsLoading;
    private bool _isInitialized;
    private bool _isDiscoverLoaded;
    private bool _isDiscoverLoading;
    private int? _launchOptionsGameFileId;
    private IReadOnlySet<int> _favoriteGameFileIds = new HashSet<int>();
    private IReadOnlySet<int> _trashGameFileIds = new HashSet<int>();
    private readonly SemaphoreSlim _libraryMarksGate = new(1, 1);
    private HashSet<int> _finishedGameFileIds = [];
    private HomeBrowseContent _homeBrowse = new([], [], [], []);
    private IReadOnlyList<LibraryGroup> _collectionGroups = [];
    private IReadOnlySet<string> _collectionNames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, string> _collectionArtworkPaths =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private LibraryItem _homeHero = LibraryItem.Empty;
    private IReadOnlyList<LibraryItem> _homeRecent = [];
    private string _idGamesStatus = string.Empty;
    private LibrarySection _activeSection = LibrarySection.Library;
    private LibraryCategoryFilter _categoryFilter = LibraryCategoryFilter.All;
    private string? _collectionFilterTag;
    private LibrarySortOrder _sortOrder = LibrarySortOrder.Title;
    private bool _sortDescending;
    private LibrarySortOrder _collectionSortOrder = LibrarySortOrder.Title;
    private bool _collectionSortDescending;
    private int _filteredCount;
    private int _homeItemsPerGroup = 10;
    private IReadOnlyList<IdGamesItem> _discoverResults = [];
    private string _discoverQuery = string.Empty;
    private int _discoverLimit = DiscoverPageSize;
    private bool _hasMoreDiscover;
    private HashSet<string> _testedThemes =
        new(StringComparer.OrdinalIgnoreCase) { "Dark" };
    private int _originalIwadLaunches;
    private int _importedCollectionCount;
    private bool _achievementNotificationsInitialized;
    private HashSet<string> _notifiedAchievementKeys =
        new(StringComparer.Ordinal);
    private HashSet<string> _unseenAchievementKeys =
        new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _achievementStateGate = new(1, 1);
    private readonly RefreshCoordinator _refreshCoordinator = new();
    private sealed record SectionState(string Search, LibrarySortOrder Sort, bool Descending,
        LibraryCategoryFilter Category, string? Collection, int? SelectedId);
    private readonly Dictionary<LibrarySection, SectionState> _sectionStates = [];
    public string NavigationSearchText => _activeSection == LibrarySection.Discover ? _discoverQuery : _searchText;
    public LibraryCategoryFilter CurrentCategoryFilter => _categoryFilter;
    public string? CurrentCollectionFilter => _collectionFilterTag;
    private LibraryStatisticsData _statistics =
        new(0, 0, 0, 0, 0, [], new SessionStatisticsData(0, 0, 0, 0, 0, 0, 0, 0));

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<AchievementItem>? AchievementOverlayRequested;
    private List<string> _pendingAchievementPopups = [];
    public event Action? ImportsRevealed;

    public void ShowLatestImports()
    {
        SetSection(LibrarySection.Downloads);
        ClearLibraryFilters();
        SelectedGame = Games.FirstOrDefault() ?? LibraryItem.Empty;
        ImportsRevealed?.Invoke();
    }

    internal void ClearLibraryFilters()
    {
        _searchText = string.Empty;
        _collectionFilterTag = null;
        _categoryFilter = LibraryCategoryFilter.All;
        OnPropertyChanged(nameof(CurrentCategoryFilter));
        ApplyFilter();
    }

    public ObservableCollection<LibraryItem> Games { get; } = new ReconciledCollection<LibraryItem>();
    public ObservableCollection<LaunchOptionChoice> SourcePortOptions { get; } = [];
    public ObservableCollection<LaunchOptionChoice> IwadOptions { get; } = [];
    public ObservableCollection<LaunchValueChoice> MapOptions { get; } = [];
    public ObservableCollection<LaunchValueChoice> SkillOptions { get; } = [];
    public ObservableCollection<IdGamesItem> DiscoverItems { get; } = [];
    public ObservableCollection<AchievementItem> Achievements { get; } = [];
    public ObservableCollection<AchievementGroup> AchievementGroups { get; } = [];
    public ObservableCollection<StatisticCardItem> AchievementSummary { get; } = [];
    public IReadOnlyList<LibraryItem> CatalogItems => _catalog;
    public IReadOnlyList<IwadLibraryStatistic> IwadStatistics => _statistics.ByIwad;

    public LibraryItem SelectedGame
    {
        get => _selectedGame;
        set
        {
            value ??= LibraryItem.Empty;
            value = value.VersionGroupTarget ?? value;
            if (ReferenceEquals(_selectedGame, value))
                return;

            _selectedGame = value;
            ResetLaunchOptions();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanLaunch));
            OnPropertyChanged(nameof(AddModVisibility));
            OnPropertyChanged(nameof(AddModButtonText));
            OnPropertyChanged(nameof(CanRefreshModMetadata));
            OnPropertyChanged(nameof(ModUpdateVisibility));
            OnPropertyChanged(nameof(IsSelectedFavorite));
            OnPropertyChanged(nameof(FavoriteButtonText));
            OnPropertyChanged(nameof(TrashButtonText));
            OnPropertyChanged(nameof(FinishedButtonText));
            OnPropertyChanged(nameof(LaunchSetupHint));
            OnPropertyChanged(nameof(LaunchSetupHintVisibility));
            NotifyPersonalSelection();
            UpdateVersionSelection();
        }
    }

    public LaunchOptionChoice? SelectedSourcePortOption
    {
        get => _selectedSourcePortOption;
        set
        {
            if (ReferenceEquals(_selectedSourcePortOption, value))
                return;

            _selectedSourcePortOption = value;
            OnPropertyChanged();
        }
    }

    public LaunchOptionChoice? SelectedIwadOption
    {
        get => _selectedIwadOption;
        set
        {
            if (ReferenceEquals(_selectedIwadOption, value))
                return;

            _selectedIwadOption = value;
            OnPropertyChanged();
        }
    }

    public string LaunchStatus
    {
        get => _launchStatus;
        private set
        {
            if (_launchStatus == value)
                return;

            _launchStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasLaunchStatus));
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (_errorMessage == value)
                return;

            _errorMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasError));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(EmptyStateVisibility));
            NotifyStatisticsChanged();
        }
    }

    public string LaunchErrorMessage
    {
        get => _launchErrorMessage;
        private set
        {
            if (_launchErrorMessage == value)
                return;

            _launchErrorMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasLaunchError));
        }
    }

    public string LibrarySummary
    {
        get => _librarySummary;
        private set
        {
            if (_librarySummary == value)
                return;

            _librarySummary = value;
            OnPropertyChanged();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (_isLoading == value)
                return;

            _isLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(LoadingVisibility));
            OnPropertyChanged(nameof(EmptyStateVisibility));
        }
    }

    public bool IsLaunching
    {
        get => _isLaunching;
        private set
        {
            if (_isLaunching == value)
                return;

            _isLaunching = value;
            OnPropertyChanged();
            NotifyLaunchStateChanged();
        }
    }

    public bool IsGameRunning
    {
        get => _isGameRunning;
        private set
        {
            if (_isGameRunning == value)
                return;

            _isGameRunning = value;
            OnPropertyChanged();
            NotifyLaunchStateChanged();
        }
    }

    public bool IsLaunchOptionsLoading
    {
        get => _isLaunchOptionsLoading;
        private set
        {
            if (_isLaunchOptionsLoading == value)
                return;

            _isLaunchOptionsLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanLaunchWithOptions));
            OnPropertyChanged(nameof(LaunchOptionsLoadingVisibility));
        }
    }

    public bool HasLaunchStatus => !string.IsNullOrWhiteSpace(LaunchStatus);
    public bool HasLaunchError => !string.IsNullOrWhiteSpace(LaunchErrorMessage);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public void DismissLaunchStatus()
    {
        LaunchStatus = string.Empty;
    }

    public bool IsEmpty => _isInitialized && !IsLoading && !HasError && _filteredCount == 0;
    public bool CanLaunch => !SelectedGame.IsPlaceholder && !IsLaunching && !IsGameRunning;
    public Visibility AddModVisibility => SelectedGame.Category == "Mod" ? Visibility.Visible : Visibility.Collapsed;
    public string AddModButtonText => GetModLoadOrder(SelectedGame.GameFileId) is { } order
        ? localization.Format("AddModCount", order.Count - 1) : localization.Get("AddMod");
    public bool CanRefreshModMetadata => CanLaunch && SelectedGame.Category != "IWAD";
    public Visibility ModUpdateVisibility => SelectedGame.Category == "Mod" ? Visibility.Visible : Visibility.Collapsed;
    public bool IsSelectedFavorite =>
        !SelectedGame.IsPlaceholder && _favoriteGameFileIds.Contains(SelectedGame.GameFileId);
    public string FavoriteButtonText =>
        IsSelectedFavorite ? localization.Get("RemoveFavorite") : localization.Get("AddFavorite");
    public bool HideTrash { get; private set; }
    public string TrashButtonText => localization.Get(SelectedGame.IsTrash ? "RemoveTrash" : "MarkTrash");
    public string FinishedButtonText => SelectedGame.IsFinished
        ? localization.Get("MarkUnfinished")
        : localization.Get("MarkFinished");
    public string SearchPlaceholder => localization.Get(
        _activeSection == LibrarySection.Discover ? "IdGamesSearch" : "Search");
    public LibrarySection ActiveSection => _activeSection;
    public HomeBrowseContent HomeBrowse
    {
        get => _homeBrowse;
        private set
        {
            _homeBrowse = value;
            OnPropertyChanged();
        }
    }

    public LaunchValueChoice? SelectedMapOption
    {
        get => _selectedMapOption;
        set
        {
            if (ReferenceEquals(_selectedMapOption, value))
                return;
            _selectedMapOption = value;
            OnPropertyChanged();
        }
    }

    public LaunchValueChoice? SelectedSkillOption
    {
        get => _selectedSkillOption;
        set
        {
            if (ReferenceEquals(_selectedSkillOption, value))
                return;
            _selectedSkillOption = value;
            OnPropertyChanged();
        }
    }
    public LibraryItem HomeHero
    {
        get => _homeHero;
        private set
        {
            _homeHero = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HomeFeaturedVisibility));
            OnPropertyChanged(nameof(HomeEmptyVisibility));
        }
    }
    public IReadOnlyList<LibraryItem> HomeRecent
    {
        get => _homeRecent;
        private set
        {
            _homeRecent = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HomeRecentVisibility));
        }
    }
    public IReadOnlyList<LibraryGroup> CollectionGroups
    {
        get => _collectionGroups;
        private set
        {
            _collectionGroups = value;
            OnPropertyChanged();
        }
    }
    public string IdGamesStatus
    {
        get => _idGamesStatus;
        private set
        {
            if (_idGamesStatus == value)
                return;
            _idGamesStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasIdGamesStatus));
        }
    }
    public bool HasIdGamesStatus => !string.IsNullOrWhiteSpace(IdGamesStatus);
    public Visibility HomeFeaturedVisibility => HomeHero.IsPlaceholder ? Visibility.Collapsed : Visibility.Visible;
    public bool CanRotateHomeFeatured { get; private set; }
    public Visibility HomeEmptyVisibility => HomeHero.IsPlaceholder && _isInitialized ? Visibility.Visible : Visibility.Collapsed;
    public bool HomeHasHiddenMods => HideTrash && HomeHero.IsPlaceholder && _catalog.Any(game => game.Category == "Mod" && game.IsTrash);
    public string HomeEmptyMessage => localization.Get(HomeHasHiddenMods ? "HomeModsHidden" : "HomeEmptyMods");
    public string HomeEmptyActionText => localization.Get(HomeHasHiddenMods ? "ShowTrash" : "ImportTooltip");
    public Visibility HomeRecentVisibility => HomeRecent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    private static readonly CultureInfo SidebarStatisticsCulture = CultureInfo.GetCultureInfo("de-DE");
    public string TotalEntriesValue => !_isInitialized ? "…" : _catalog.Count.ToString("N0", SidebarStatisticsCulture);
    public string TotalMapsValue => !_isInitialized ? "…" : _catalog.Sum(game => game.MapCount).ToString("N0", SidebarStatisticsCulture);
    public string TotalPlayedHoursValue =>
        !_isInitialized ? "…" : (_catalog.Sum(game => game.MinutesPlayed) / 60d).ToString("N1", SidebarStatisticsCulture);
    public string PlayedEntriesValue => !_isInitialized ? "…" : _statistics.Played.ToString("N0", SidebarStatisticsCulture);
    public string UnplayedEntriesValue => !_isInitialized ? "…" : _statistics.Unplayed.ToString("N0", SidebarStatisticsCulture);
    public string FinishedEntriesValue => !_isInitialized ? "…" : _statistics.Finished.ToString("N0", SidebarStatisticsCulture);
    public int UnseenAchievementCount => _unseenAchievementKeys.Count;
    public Visibility AchievementBadgeVisibility =>
        UnseenAchievementCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    public bool IsDiscoverLoading
    {
        get => _isDiscoverLoading;
        private set
        {
            if (_isDiscoverLoading == value)
                return;
            _isDiscoverLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DiscoverLoadingVisibility));
            OnPropertyChanged(nameof(CanLoadMoreDiscover));
        }
    }
    public Visibility HomeVisibility =>
        _activeSection == LibrarySection.Home ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DiscoverVisibility =>
        _activeSection == LibrarySection.Discover ? Visibility.Visible : Visibility.Collapsed;
    public Visibility GenerateVisibility =>
        _activeSection == LibrarySection.Generate ? Visibility.Visible : Visibility.Collapsed;

    public IReadOnlyList<LibraryItem> GeneratedMods { get; private set; } = [];
    public Visibility GeneratedModsVisibility => GeneratedMods.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility GeneratedModsEmptyVisibility => GeneratedMods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MultiplayerVisibility => _activeSection == LibrarySection.Multiplayer ? Visibility.Visible : Visibility.Collapsed;
    public Visibility StandardToolbarVisibility =>
        _activeSection is LibrarySection.Generate or LibrarySection.Multiplayer ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CollectionsVisibility =>
        _activeSection == LibrarySection.Collections ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AchievementsVisibility =>
        _activeSection == LibrarySection.Achievements ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DebugVisibility =>
        _activeSection == LibrarySection.Debug ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LibraryVisibility =>
        _activeSection is LibrarySection.Home
            or LibrarySection.Discover
            or LibrarySection.Generate
            or LibrarySection.Multiplayer
            or LibrarySection.Collections
            or LibrarySection.Achievements
            or LibrarySection.Debug
            ? Visibility.Collapsed
            : Visibility.Visible;
    public Visibility DiscoverLoadingVisibility =>
        IsDiscoverLoading ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LoadMoreDiscoverVisibility =>
        _hasMoreDiscover ? Visibility.Visible : Visibility.Collapsed;
    public bool CanLoadMoreDiscover => _hasMoreDiscover && !IsDiscoverLoading;
    public string SectionTitle => _activeSection switch
    {
        LibrarySection.Home => localization.Get("Home"),
        LibrarySection.Favorites => localization.Get("Favorites"),
        LibrarySection.Queue => localization.Get("PlayLater"),
        LibrarySection.Recent => localization.Get("Recent"),
        LibrarySection.Downloads => localization.Get("Downloads"),
        LibrarySection.Discover => localization.Get("Discover"),
        LibrarySection.Generate => localization.Get("Generate"),
        LibrarySection.Multiplayer => localization.Get("Multiplayer"),
        LibrarySection.Collections => localization.Get("Collections"),
        LibrarySection.Achievements => localization.Get("Achievements"),
        LibrarySection.Debug => localization.Get("Debug"),
        _ => localization.Get("MyLibrary"),
    };
    internal string EmptyStateActionKey
    {
        get
        {
            if (_catalog.Count == 0) return "ImportAction";
            if (_searchText.Length > 0 || _categoryFilter != LibraryCategoryFilter.All || _collectionFilterTag is not null)
                return "ClearFilters";
            if (HideTrash && _filteredCount == 0 && InCurrentSection(_catalog).Any(game => game.IsTrash))
                return "ShowTrash";
            return "Library";
        }
    }

    public string EmptyStateMessage => EmptyStateActionKey switch
    {
        "ClearFilters" => localization.Get("FilterNoMatches"),
        "ShowTrash" => localization.Get("FilterNoMatches"),
        _ => localization.Get(_activeSection switch
        {
            LibrarySection.Favorites => "FavoritesEmpty",
            LibrarySection.Recent => "RecentEmpty",
            LibrarySection.Downloads => "DownloadsEmpty",
            LibrarySection.Queue => "QueueEmpty",
            LibrarySection.Collections => "CollectionsEmpty",
            LibrarySection.Discover => "DiscoverEmpty",
            _ => "LibraryEmpty",
        }),
    };
    public bool CanLaunchWithOptions =>
        CanLaunch && !IsLaunchOptionsLoading;
    public string EmptyStateActionText => localization.Get(EmptyStateActionKey);
    public string LaunchSetupHint => localization.Get("LaunchSetupHint");
    public Visibility LaunchSetupHintVisibility => !SelectedGame.IsPlaceholder
        && (SelectedGame.NeedsSourcePort || SelectedGame.NeedsIwad) ? Visibility.Visible : Visibility.Collapsed;
    public string LaunchButtonText => IsLaunching
        ? localization.Get("Launching")
        : IsGameRunning
            ? localization.Get("GameRunning")
            : SelectedGame.Category == "IWAD" && SelectedGame.DisplayVersion.Length > 0
                ? localization.Get("Play") + " " + SelectedGame.DisplayVersion : localization.Get("Play");
    public Visibility LoadingVisibility => IsLoading ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LaunchingVisibility =>
        IsLaunching || IsGameRunning ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LaunchOptionsLoadingVisibility =>
        IsLaunchOptionsLoading ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmptyStateVisibility => IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    public LibrarySortOrder SortOrder => _sortOrder;
    public bool SortDescending => _sortDescending;
    public LibrarySortOrder CollectionSortOrder => _collectionSortOrder;
    public bool CollectionSortDescending => _collectionSortDescending;

    public Task LoadAsync(CancellationToken cancellationToken = default, UserLibraryState? initialState = null, Action? catalogRead = null)
    {
        return LoadCatalogAsync(forceRefresh: false, preferredGameFileId: null, cancellationToken, initialState, catalogRead);
    }

    internal Task LoadStartupAsync(CancellationToken token, UserLibraryState? state, Action catalogRead, LibrarySnapshot? snapshot) =>
        LoadCatalogAsync(forceRefresh: false, preferredGameFileId: null, token, state, catalogRead, snapshot);

    public Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        int? preferredGameFileId = SelectedGame.IsPlaceholder
            ? null
            : SelectedGame.GameFileId;
        return LoadCatalogAsync(
            forceRefresh: true,
            preferredGameFileId,
            cancellationToken);
    }

    public void Filter(string searchText)
    {
        _searchText = searchText.Trim();
        ApplyFilter();
    }

    public void SetSection(LibrarySection section)
    {
        if (_activeSection == section)
            return;

        _sectionStates[_activeSection] = new(_searchText, _sortOrder, _sortDescending,
            _categoryFilter, _collectionFilterTag, SelectedGame.IsPlaceholder ? null : SelectedGame.GameFileId);
        var state = _sectionStates.GetValueOrDefault(section)
            ?? new SectionState(string.Empty, LibrarySortOrder.Title, false, LibraryCategoryFilter.All, null, null);
        _searchText = state.Search;
        _sortOrder = state.Sort;
        _sortDescending = state.Descending;
        _categoryFilter = state.Category;
        _collectionFilterTag = state.Collection;
        _activeSection = section;
        if (section == LibrarySection.Achievements)
            MarkAchievementNotificationsSeen();
        OnPropertyChanged(nameof(SectionTitle));
        OnPropertyChanged(nameof(ActiveSection));
        OnPropertyChanged(nameof(HomeVisibility));
        OnPropertyChanged(nameof(DiscoverVisibility));
        OnPropertyChanged(nameof(GenerateVisibility));
        OnPropertyChanged(nameof(MultiplayerVisibility));
        OnPropertyChanged(nameof(StandardToolbarVisibility));
        OnPropertyChanged(nameof(CollectionsVisibility));
        OnPropertyChanged(nameof(AchievementsVisibility));
        OnPropertyChanged(nameof(DebugVisibility));
        OnPropertyChanged(nameof(LibraryVisibility));
        OnPropertyChanged(nameof(SearchPlaceholder));

        if (section == LibrarySection.Home)
            RebuildHomeGroups(rotateFeatured: true);
        else if (section == LibrarySection.Collections)
            UpdateSectionSummary();
        else if (section != LibrarySection.Discover)
            ApplyFilter(state.SelectedId);
        else
            UpdateSectionSummary();
    }

    public Task<DatabaseHealthReport> CheckDatabaseHealthAsync(
        bool repair,
        CancellationToken cancellationToken = default) =>
        nativeLibraryService.CheckDatabaseHealthAsync(repair, cancellationToken);

    public async Task ExportPortableBundleAsync(
        IReadOnlyCollection<int> gameFileIds,
        string destinationPath,
        bool includeGeneralMetadata,
        bool includePersonalMetadata,
        bool includeScreenshots,
        bool includeTitleArtwork,
        bool includeCollections,
        bool includeMapPreviews = false,
        CancellationToken cancellationToken = default,
        bool referenceIdGames = false)
    {
        var state = await userLibraryStateStore.LoadAsync(cancellationToken);
        await nativeLibraryService.ExportPortableBundleAsync(
            gameFileIds,
            destinationPath,
            new PortableBundleExportOptions(
                includeGeneralMetadata,
                includePersonalMetadata,
                includeScreenshots,
                includeTitleArtwork,
                includeCollections,
                state.FavoriteGameFileIds,
                state.CollectionArtworkPaths,
                new HashSet<string>(
                    state.LibraryFilterTags,
                    StringComparer.OrdinalIgnoreCase),
                includeMapPreviews, referenceIdGames),
            cancellationToken);
    }

    public async Task<PortableBundleImportResult> ImportPortableBundleAsync(
        string sourcePath,
        PortableBundleImportOptions options,
        CancellationToken cancellationToken = default,
        (string Name, IReadOnlySet<int> GameIds)? installedCollectionMembers = null)
    {
        var result = await nativeLibraryService.ImportPortableBundleAsync(
            sourcePath,
            options,
            cancellationToken);
        if (installedCollectionMembers is { } members && result.Collections.FirstOrDefault(name =>
                string.Equals(name, DatabaseTextSanitizer.SingleLine(members.Name), StringComparison.OrdinalIgnoreCase)) is { } importedCollection)
        {
            await nativeLibraryService.AddGamesToCollectionAsync(importedCollection, members.GameIds, cancellationToken);
        }
        if (result.Collections.Count > 0
            || result.FavoriteGameFileIds.Count > 0
            || result.CollectionArtworkPaths.Count > 0
            || result.LibraryFilterCollections.Count > 0)
        {
            var saved = await userLibraryStateStore.UpdateAsync(state =>
            {
                var favorites = new HashSet<int>(state.FavoriteGameFileIds);
                favorites.UnionWith(result.FavoriteGameFileIds);
                if (state.TrashGameFileIds is { } trash)
                    favorites.ExceptWith(trash);
                var artworkPaths = new Dictionary<string, string>(state.CollectionArtworkPaths, StringComparer.OrdinalIgnoreCase);
                foreach (var pair in result.CollectionArtworkPaths)
                    artworkPaths[pair.Key] = pair.Value;
                return state with
                {
                    ImportedCollectionCount = state.ImportedCollectionCount + (result.Collections.Count > 0 ? 1 : 0),
                    FavoriteGameFileIds = favorites,
                    CollectionArtworkPaths = artworkPaths,
                    LibraryFilterTags = state.LibraryFilterTags.Union(result.LibraryFilterCollections, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                        .ToArray(),
                };
            }, cancellationToken);
            _importedCollectionCount = saved.ImportedCollectionCount;
        }
        await LoadCatalogAsync(true, null, cancellationToken);
        if (result.ImportedEntries > 0)
            ShowLatestImports();
        return result;
    }

    public Task<PortableBundleInspection> InspectPortableBundleAsync(
        string sourcePath,
        CancellationToken cancellationToken = default) =>
        nativeLibraryService.InspectPortableBundleAsync(
            sourcePath,
            cancellationToken);

    public async Task DeleteCollectionAsync(
        int tagId,
        CancellationToken cancellationToken = default)
    {
        await nativeLibraryService.DeleteCollectionAsync(tagId, cancellationToken);
        await LoadCatalogAsync(
            true,
            SelectedGame.IsPlaceholder ? null : SelectedGame.GameFileId,
            cancellationToken);
    }

    public async Task CreateCollectionAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        await nativeLibraryService.CreateCollectionAsync(name, cancellationToken);
        await LoadCatalogAsync(
            true,
            SelectedGame.IsPlaceholder ? null : SelectedGame.GameFileId,
            cancellationToken);
    }

    public void SetCategoryFilter(LibraryCategoryFilter filter)
    {
        if (_categoryFilter == filter && _collectionFilterTag is null)
            return;

        _collectionFilterTag = null;
        _categoryFilter = filter;
        OnPropertyChanged(nameof(CurrentCategoryFilter));
        ApplyFilter();
    }

    public void SelectGame(int gameFileId)
    {
        var game = Games.FirstOrDefault(item => item.GameFileId == gameFileId)
            ?? _catalog.FirstOrDefault(item => item.GameFileId == gameFileId);
        if (game is not null)
            SelectedGame = game;
    }

    public void SetCollectionFilter(string? tag)
    {
        var normalized = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();
        if (string.Equals(_collectionFilterTag, normalized, StringComparison.OrdinalIgnoreCase))
            return;

        _collectionFilterTag = normalized;
        _categoryFilter = LibraryCategoryFilter.All;
        OnPropertyChanged(nameof(CurrentCategoryFilter));
        ApplyFilter();
    }

    public void SetCollectionArtworkPaths(
        IReadOnlyDictionary<string, string> artworkPaths)
    {
        _collectionArtworkPaths = new Dictionary<string, string>(
            artworkPaths,
            StringComparer.OrdinalIgnoreCase);
        RebuildCollectionGroups();
    }

    public void SetSortOrder(LibrarySortOrder sortOrder, bool toggleDirection = false)
    {
        if (toggleDirection && _sortOrder == sortOrder)
            _sortDescending = !_sortDescending;
        else if (_sortOrder == sortOrder && !_sortDescending)
            return;
        else
        {
            _sortOrder = sortOrder;
            _sortDescending = false;
        }
        ApplyFilter();
    }

    public void SetCollectionSortOrder(
        LibrarySortOrder sortOrder,
        bool toggleDirection = false)
    {
        if (toggleDirection && _collectionSortOrder == sortOrder)
            _collectionSortDescending = !_collectionSortDescending;
        else if (_collectionSortOrder == sortOrder
                 && !_collectionSortDescending)
            return;
        else
        {
            _collectionSortOrder = sortOrder;
            _collectionSortDescending = false;
        }
        RebuildCollectionGroups();
    }

    public async Task SetFinishedAsync(
        int gameFileId,
        bool isFinished,
        CancellationToken cancellationToken = default)
    {
        if (isFinished)
            _finishedGameFileIds.Add(gameFileId);
        else
            _finishedGameFileIds.Remove(gameFileId);

        var item = _catalog.FirstOrDefault(game => game.GameFileId == gameFileId);
        if (item is not null)
            item.IsFinished = isFinished;

        await nativeLibraryService.SetGameFinishedAsync(
            gameFileId,
            isFinished,
            cancellationToken);
        await ReloadPersonalDataAsync(cancellationToken);
        _statistics = _statistics with
        {
            Finished = Math.Max(0, _statistics.Finished + (isFinished ? 1 : -1)),
        };
        OnPropertyChanged(nameof(FinishedButtonText));
        RebuildHomeGroups();
        RebuildCollectionGroups();
        await RebuildAchievementsAsync();
        NotifyStatisticsChanged();
        if (_sortOrder == LibrarySortOrder.Finished)
            ApplyFilter(gameFileId);
    }

    public Task ToggleSelectedFinishedAsync(
        CancellationToken cancellationToken = default)
    {
        if (SelectedGame.IsPlaceholder)
            return Task.CompletedTask;
        return SetFinishedAsync(
            SelectedGame.GameFileId,
            !SelectedGame.IsFinished,
            cancellationToken);
    }

    public Task<GameCollectionsData> LoadSelectedCollectionsAsync(
        CancellationToken cancellationToken = default)
    {
        if (SelectedGame.IsPlaceholder)
            throw new InvalidOperationException(localization.Get("SelectEntry"));
        return nativeLibraryService.LoadGameCollectionsAsync(
            SelectedGame.GameFileId,
            cancellationToken);
    }

    public async Task SaveSelectedCollectionsAsync(
        IReadOnlySet<int> tagIds,
        string? newCollectionName,
        CancellationToken cancellationToken = default)
    {
        if (SelectedGame.IsPlaceholder)
            return;
        var gameFileId = SelectedGame.GameFileId;
        await nativeLibraryService.SaveGameCollectionsAsync(
            gameFileId,
            tagIds,
            newCollectionName,
            cancellationToken);
        await LoadCatalogAsync(true, gameFileId, cancellationToken);
    }

    public void SetGenerateSummary(string summary)
    {
        if (_activeSection == LibrarySection.Generate)
            LibrarySummary = summary;
    }

    public async Task AddGamesToCollectionAsync(
        string collectionName,
        IReadOnlySet<int> gameFileIds,
        CancellationToken cancellationToken = default,
        bool createOnly = false)
    {
        await nativeLibraryService.AddGamesToCollectionAsync(
            collectionName,
            gameFileIds,
            cancellationToken,
            createOnly);
        int? selectedId = SelectedGame.IsPlaceholder
            ? null
            : SelectedGame.GameFileId;
        await LoadCatalogAsync(true, selectedId, cancellationToken);
    }

    public Task ToggleSelectedFavoriteAsync(CancellationToken cancellationToken = default) =>
        ToggleLibraryMarkAsync(SelectedGame.GameFileId, trash: false, cancellationToken);

    public Task ToggleTrashAsync(int gameFileId, CancellationToken cancellationToken = default) =>
        ToggleLibraryMarkAsync(gameFileId, trash: true, cancellationToken);

    private async Task ToggleLibraryMarkAsync(int gameFileId, bool trash, CancellationToken cancellationToken)
    {
        var acquired = false;
        try
        {
            await _libraryMarksGate.WaitAsync(cancellationToken);
            acquired = true;
            if (!_catalog.Any(game => game.GameFileId == gameFileId))
                return;

            var state = await userLibraryStateStore.UpdateAsync(current =>
            {
                var favorites = new HashSet<int>(current.FavoriteGameFileIds);
                var trashed = new HashSet<int>(current.TrashGameFileIds ?? Enumerable.Empty<int>());
                var (mark, opposite) = trash ? (trashed, favorites) : (favorites, trashed);
                if (!mark.Remove(gameFileId))
                {
                    mark.Add(gameFileId);
                    opposite.Remove(gameFileId);
                }

                return current with { FavoriteGameFileIds = favorites, TrashGameFileIds = trashed };
            }, cancellationToken);

            var wasTrash = _trashGameFileIds.Contains(gameFileId);
            ApplyLibraryMarks(state);
            var isTrash = _trashGameFileIds.Contains(gameFileId);
            var item = _catalog.FirstOrDefault(game => game.GameFileId == gameFileId);
            if (item is not null)
            {
                item.IsFavorite = _favoriteGameFileIds.Contains(gameFileId);
                item.IsTrash = isTrash;
            }
            OnPropertyChanged(nameof(IsSelectedFavorite));
            OnPropertyChanged(nameof(FavoriteButtonText));
            OnPropertyChanged(nameof(TrashButtonText));

            if (HideTrash && wasTrash != isTrash)
                RefreshTrashVisibility();
            else
            {
                if (_activeSection == LibrarySection.Favorites)
                    ApplyFilter();
                else if (item?.Category == "IWAD")
                    RebuildVersionRows();
                RebuildHomeGroups();
            }
            await RebuildAchievementsAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            LaunchErrorMessage = localization.Format(trash ? "TrashSaveFailed" : "FavoriteSaveFailed", exception.Message);
        }
        finally
        {
            if (acquired)
                _libraryMarksGate.Release();
        }
    }

    public async Task SetHideTrashAsync(bool hideTrash, CancellationToken cancellationToken = default)
    {
        await _libraryMarksGate.WaitAsync(cancellationToken);
        try
        {
            if (HideTrash == hideTrash)
                return;

            var state = await userLibraryStateStore.UpdateAsync(current => current with { HideTrash = hideTrash }, cancellationToken);
            ApplyLibraryMarks(state);
            RefreshTrashVisibility();
        }
        finally
        {
            _libraryMarksGate.Release();
        }
    }

    private async Task<UserLibraryState> LoadLibraryMarksAsync(CancellationToken cancellationToken, UserLibraryState? initialState)
    {
        await _libraryMarksGate.WaitAsync(cancellationToken);
        try
        {
            var state = initialState ?? await userLibraryStateStore.LoadAsync(cancellationToken);
            ApplyLibraryMarks(state);
            return state;
        }
        finally
        {
            _libraryMarksGate.Release();
        }
    }

    private void ApplyLibraryMarks(UserLibraryState state)
    {
        _favoriteGameFileIds = state.FavoriteGameFileIds;
        _trashGameFileIds = state.TrashGameFileIds ?? new HashSet<int>();
        if (HideTrash == state.HideTrash)
            return;

        HideTrash = state.HideTrash;
        OnPropertyChanged(nameof(HideTrash));
    }

    private IEnumerable<LibraryItem> VisibleCatalog() =>
        HideTrash ? _catalog.Where(game => !game.IsTrash) : _catalog;

    private void RefreshTrashVisibility()
    {
        ApplyFilter();
        RebuildCollectionGroups();
        RebuildHomeGroups();
        RebuildGeneratedMods();
    }

    private void RebuildGeneratedMods()
    {
        GeneratedMods = VisibleCatalog().Where(game => game.Category == "Mod"
                && (game.FileName.StartsWith(@"Mods\Generated\", StringComparison.OrdinalIgnoreCase)
                    || game.FileName.StartsWith("Mods/Generated/", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(game => game.DownloadedAt ?? game.ReleaseDateAt)
            .ThenByDescending(game => game.GameFileId)
            .ToArray();
        OnPropertyChanged(nameof(GeneratedMods));
        OnPropertyChanged(nameof(GeneratedModsVisibility));
        OnPropertyChanged(nameof(GeneratedModsEmptyVisibility));
    }

    public Task ImportFileAsync(
        string filePath,
        ImportFileConflictResolution conflictResolution,
        CancellationToken cancellationToken = default)
    {
        return ImportNativeFileAsync(filePath, conflictResolution, cancellationToken);
    }

    public async Task<ModImportSummary> ImportFilesAsync(IReadOnlyList<ModImportRequest> requests,
        IProgress<ModImportProgress>? progress, CancellationToken cancellationToken, string? collection = null)
    {
        var iwads = _categoryFilter == LibraryCategoryFilter.Iwads;
        var summary = await new ModImportBatch(nativeLibraryService, GetPortableRoot()).RunAsync(requests, progress, cancellationToken, iwads);
        if (summary.HasChanges)
        {
            try
            {
                if (!iwads && !string.IsNullOrWhiteSpace(collection) && summary.NewModIds.Count > 0)
                    await nativeLibraryService.AddGamesToCollectionAsync(collection, summary.NewModIds.ToHashSet(),
                        CancellationToken.None, createIfMissing: true);
            }
            finally
            {
                await LoadCatalogAsync(true, null, CancellationToken.None);
            }
            if (!iwads) ShowLatestImports();
        }
        return summary;
    }

    public Task<GameEditData> LoadSelectedGameForEditAsync(
        CancellationToken cancellationToken = default)
    {
        if (SelectedGame.IsPlaceholder)
            throw new InvalidOperationException(localization.Get("SelectEntry"));
        return nativeLibraryService.LoadGameAsync(SelectedGame.GameFileId, cancellationToken);
    }

    public async Task SaveGameAsync(
        GameEditData game,
        CancellationToken cancellationToken = default)
    {
        await nativeLibraryService.UpdateGameAsync(game, cancellationToken);
        LaunchErrorMessage = string.Empty;
        LaunchStatus = localization.Format("GameSaved", game.Title);
        await LoadCatalogAsync(true, game.GameFileId, cancellationToken);
    }

    public Task<IReadOnlyList<IdGamesItem>> FindSelectedIdGamesMatchesAsync(
        CancellationToken cancellationToken = default)
    {
        if (SelectedGame.IsPlaceholder)
            throw new InvalidOperationException(localization.Get("SelectEntry"));
        if (SelectedGame.Category == "IWAD")
            throw new InvalidOperationException(localization.Get("IwadMetadataProtected"));
        return idGamesService.FindMatchesAsync(
            SelectedGame.FileName,
            SelectedGame.Title,
            cancellationToken);
    }

    public async Task RefreshSelectedLocalArchiveAsync(IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!CanRefreshModMetadata) throw new InvalidOperationException(localization.Get("IwadMetadataProtected"));
        var id = SelectedGame.GameFileId;
        var result = await nativeLibraryService.RefreshGameFromLocalArchiveAsync(id, progress, cancellationToken);
        LaunchErrorMessage = string.Empty;
        LaunchStatus = localization.Format(result.ArtworkImported ? "LocalArchiveRefreshedArtwork" : "LocalArchiveRefreshed", result.MapCount);
        await LoadCatalogAsync(true, id, cancellationToken);
    }

    public async Task ApplySelectedIdGamesMetadataAsync(
        IdGamesItem item,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        IReadOnlySet<string>? fieldsToUpdate = null)
    {
        if (SelectedGame.IsPlaceholder)
            throw new InvalidOperationException(localization.Get("SelectEntry"));
        if (SelectedGame.Category == "IWAD")
            throw new InvalidOperationException(localization.Get("IwadMetadataProtected"));
        var gameFileId = SelectedGame.GameFileId;
        var artworkImported = await ApplyIdGamesMetadataAsync(
            gameFileId,
            item,
            downloadRemoteArtwork: true,
            progress,
            cancellationToken,
            fieldsToUpdate);
        LaunchErrorMessage = string.Empty;
        LaunchStatus = localization.Format(
            artworkImported
                ? "IdGamesMetadataUpdatedArtwork"
                : "IdGamesMetadataUpdated",
            item.Title);
        await LoadCatalogAsync(true, gameFileId, cancellationToken);
    }

    public async Task<IdGamesBulkRefreshResult> RefreshLinkedIdGamesMetadataAsync(
        IProgress<IdGamesBulkRefreshProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var linkedItems = _catalog
            .Where(item => item.IdGamesId.HasValue && item.Category != "IWAD")
            .GroupBy(item => item.GameFileId)
            .Select(group => group.First())
            .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var updated = 0;
        var artworkImported = 0;
        var failed = 0;
        for (var index = 0; index < linkedItems.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var game = linkedItems[index];
            progress?.Report(new IdGamesBulkRefreshProgress(
                index,
                linkedItems.Length,
                game.Title));
            try
            {
                var item = await idGamesService.RefreshByIdAsync(
                    game.IdGamesId!.Value,
                    cancellationToken);
                if (item is null)
                {
                    failed++;
                    continue;
                }
                if (await ApplyIdGamesMetadataAsync(
                        game.GameFileId,
                        item,
                        downloadRemoteArtwork: false,
                        progress: null,
                        cancellationToken))
                {
                    artworkImported++;
                }
                updated++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                failed++;
            }
        }
        progress?.Report(new IdGamesBulkRefreshProgress(
            linkedItems.Length,
            linkedItems.Length,
            string.Empty));
        int? selectedId = SelectedGame.IsPlaceholder
            ? null
            : SelectedGame.GameFileId;
        await LoadCatalogAsync(true, selectedId, cancellationToken);
        return new IdGamesBulkRefreshResult(
            linkedItems.Length,
            updated,
            artworkImported,
            failed);
    }

    private async Task<bool> ApplyIdGamesMetadataAsync(
        int gameFileId,
        IdGamesItem item,
        bool downloadRemoteArtwork,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        IReadOnlySet<string>? fieldsToUpdate = null)
    {
        progress?.Report(0.08);
        await nativeLibraryService.UpdateGameFromIdGamesAsync(
            gameFileId,
            item,
            cancellationToken,
            fieldsToUpdate);
        progress?.Report(0.55);
        var artworkImported = false;
        try
        {
            var localArchive =
                await nativeLibraryService.ResolveManagedGameFileAsync(
                    gameFileId,
                    cancellationToken);
            if (!string.IsNullOrWhiteSpace(localArchive)
                && File.Exists(localArchive))
            {
                artworkImported =
                    await nativeLibraryService.TryImportTitlePicAsync(
                        gameFileId,
                        localArchive,
                        cancellationToken);
                progress?.Report(0.78);
            }
            if (!artworkImported && downloadRemoteArtwork)
            {
                var temporaryPath = Path.Combine(
                    Path.GetTempPath(),
                    $"DoomLauncher-artwork-{Guid.NewGuid():N}-{Path.GetFileName(item.FileName)}");
                try
                {
                    await idGamesService.DownloadAsync(
                        item,
                        temporaryPath,
                        progress: null,
                        cancellationToken);
                    artworkImported =
                        await nativeLibraryService.TryImportTitlePicAsync(
                            gameFileId,
                            temporaryPath,
                            cancellationToken);
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or HttpRequestException)
        {
            System.Diagnostics.Trace.TraceWarning("Optional artwork: {0}", exception);
            // Metadata remains authoritative even if optional artwork is absent
            // or the remote archive cannot be inspected.
        }
        progress?.Report(1.0);
        return artworkImported;
    }

    public Task<LauncherSettingsData> LoadNativeSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        return nativeLibraryService.LoadSettingsAsync(cancellationToken);
    }

    public Task RefreshLocalizationAsync(CancellationToken cancellationToken = default)
    {
        NotifyLocalizationChanged();
        RebuildHomeGroups();
        RebuildCollectionGroups();
        NotifyStatisticsChanged();
        return RefreshAsync(cancellationToken);
    }

    public void NotifyLocalizationChanged()
    {
        NotifyPersonalSelection();
        OnPropertyChanged(nameof(SectionTitle));
        NotifyEmptyStateChanged();
        OnPropertyChanged(nameof(FavoriteButtonText));
        OnPropertyChanged(nameof(TrashButtonText));
        OnPropertyChanged(nameof(LaunchButtonText));
        OnPropertyChanged(nameof(AddModButtonText));
        OnPropertyChanged(nameof(FinishedButtonText));
        OnPropertyChanged(nameof(SearchPlaceholder));
    }

    public async Task SaveNativeSettingsAsync(
        LauncherSettingsData settings,
        CancellationToken cancellationToken = default)
    {
        await nativeLibraryService.UpdateSettingsAsync(settings, cancellationToken);
        _homeItemsPerGroup = Math.Clamp(settings.HomeItemsPerGroup, 1, 20);
        LaunchErrorMessage = string.Empty;
        LaunchStatus = localization.Get("SettingsSaved");
        await LoadCatalogAsync(true, SelectedGame.IsPlaceholder ? null : SelectedGame.GameFileId, cancellationToken);
    }

    private async Task ImportNativeFileAsync(
        string filePath,
        ImportFileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        LaunchStatus = string.Empty;
        LaunchErrorMessage = string.Empty;
        try
        {
            var result = await nativeLibraryService.ImportAsync(
                filePath,
                conflictResolution,
                cancellationToken);
            if (result.WasSkipped)
            {
                LaunchStatus = localization.Get("ImportSkipped");
                return;
            }
            LaunchStatus = localization.Format("NativeImported", result.FileName);
            await LoadCatalogAsync(true, result.GameFileId, cancellationToken);
            ShowLatestImports();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            LaunchErrorMessage = localization.Format("ImportFailed", exception.Message);
        }
    }

    public async Task LaunchSelectedAsync(CancellationToken cancellationToken = default)
    {
        if (!CanLaunch)
            return;

        await LaunchAsync(SelectedGame, SelectedRequest(false), cancellationToken);
    }

    internal GameLaunchRequest SelectedRequest(bool withOptions)
    {
        var game = SelectedGame;
        return new GameLaunchRequest(game.GameFileId, game.Title,
            withOptions ? SelectedSourcePortOption?.Id : null,
            withOptions ? SelectedIwadOption?.Id : null,
            withOptions ? SelectedMapOption?.Value : string.Empty,
            withOptions ? SelectedSkillOption?.Value : string.Empty,
            ModLoadOrder: GetModLoadOrder(game.GameFileId));
    }

    public async Task LoadLaunchOptionsAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedGame.IsPlaceholder
            || IsLaunchOptionsLoading
            || _launchOptionsGameFileId == SelectedGame.GameFileId)
        {
            return;
        }

        var gameFileId = SelectedGame.GameFileId;
        IsLaunchOptionsLoading = true;
        LaunchErrorMessage = string.Empty;

        try
        {
            var result = await launchOptionsCatalog.LoadAsync(gameFileId, cancellationToken);
            var definitions = await nativeLibraryService.LoadGameAsync(gameFileId, cancellationToken);
            if (SelectedGame.GameFileId != gameFileId)
                return;

            IEnumerable<LaunchOptionChoice> PreserveMissing(IEnumerable<LaunchOptionChoice> choices, int? assigned, string key) =>
                assigned is int id && !choices.Any(c => c.Id == id)
                    ? choices.Prepend(new LaunchOptionChoice(id, localization.Format("MissingLink", localization.Get(key), id)))
                    : choices;
            ReplaceItems(SourcePortOptions, PreserveMissing(result.SourcePorts, definitions.SourcePortId, "SourcePort"));
            var iwads = ModIwadChoices(result.Iwads.Select(choice => new NativeChoice(choice.Id, choice.Name)).ToArray(), definitions.IwadId);
            ReplaceItems(IwadOptions, PreserveMissing(iwads.Select(choice => new LaunchOptionChoice(choice.Id, choice.Name)),
                definitions.IwadId, "Iwad"));
            ReplaceItems(MapOptions, result.Maps);
            ReplaceItems(SkillOptions, result.Skills);
            _launchOptionsGameFileId = gameFileId;
            SelectedSourcePortOption = SourcePortOptions.FirstOrDefault(choice => choice.Id == definitions.SourcePortId) ?? SourcePortOptions.FirstOrDefault();
            SelectedIwadOption = IwadOptions.FirstOrDefault(choice => choice.Id == definitions.IwadId) ?? IwadOptions.FirstOrDefault();
            SelectedMapOption = MapOptions.FirstOrDefault();
            SelectedSkillOption = SkillOptions.FirstOrDefault();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            LaunchErrorMessage = localization.Format("OptionsLoadFailed", exception.Message);
        }
        finally
        {
            IsLaunchOptionsLoading = false;
        }
    }

    public async Task SaveLaunchDefinitionsAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedGame.IsPlaceholder || IsLaunchOptionsLoading) return;
        var gameId = SelectedGame.GameFileId;
        var sourcePortId = SelectedSourcePortOption?.Id;
        var iwadId = SelectedIwadOption?.Id;
        var game = await nativeLibraryService.LoadGameAsync(gameId, cancellationToken);
        await nativeLibraryService.UpdateGameAsync(game with
        { SourcePortId = sourcePortId, IwadId = iwadId }, cancellationToken);
        _launchOptionsGameFileId = null;
        await LoadCatalogAsync(true, SelectedGame.IsPlaceholder ? gameId : SelectedGame.GameFileId, cancellationToken);
        LaunchStatus = localization.Get("LaunchChoicesSaved");
    }

    internal async Task<(IReadOnlyList<LaunchOptionChoice> Choices, int? Assigned)> LoadSidebarLaunchChoicesAsync(
        int gameId, bool editGame)
    {
        var options = await launchOptionsCatalog.LoadAsync(gameId);
        var entry = await nativeLibraryService.LoadGameAsync(gameId);
        if (!editGame)
            return (options.SourcePorts, entry.SourcePortId);

        var games = ModIwadChoices(options.Iwads.Select(option => new NativeChoice(option.Id, option.Name)).ToArray(), entry.IwadId);
        return (games.Select(game => new LaunchOptionChoice(game.Id, game.Name)).ToArray(), entry.IwadId);
    }

    internal async Task SaveSidebarLaunchChoiceAsync(int gameId, bool editGame, int? choiceId)
    {
        await nativeLibraryService.UpdateLaunchDefinitionAsync(gameId, editGame, choiceId);
        _launchOptionsGameFileId = null;
        await LoadCatalogAsync(true, SelectedGame.IsPlaceholder ? gameId : SelectedGame.GameFileId, CancellationToken.None);
        LaunchStatus = localization.Get("LaunchChoicesSaved");
    }

    public async Task LaunchSelectedWithOptionsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!CanLaunchWithOptions)
            return;

        await LaunchAsync(SelectedGame, SelectedRequest(true), cancellationToken);
    }

    private async Task LaunchAsync(
        LibraryItem selectedGame,
        GameLaunchRequest request,
        CancellationToken cancellationToken)
    {
        LaunchStatus = string.Empty;
        LaunchErrorMessage = string.Empty;
        IsLaunching = true;

        try
        {
            if (request.Multiplayer is null && request.ModLoadOrder is null)
                request = request with { ModLoadOrder = GetModLoadOrder(request.GameFileId) };
            var result = await launchService.LaunchAsync(request, cancellationToken);

            if (string.Equals(
                    selectedGame.Category,
                    "IWAD",
                    StringComparison.OrdinalIgnoreCase))
            {
                var state = await userLibraryStateStore.UpdateAsync(
                    current => current with { OriginalIwadLaunches = current.OriginalIwadLaunches + 1 },
                    cancellationToken);
                _originalIwadLaunches = state.OriginalIwadLaunches;
            }

            IsLaunching = false;
            IsGameRunning = true;
            LaunchStatus = localization.Format(
                "ProcessRunning",
                localization.Format("StartedWithSourcePort", request.DisplayName, result.SourcePortName),
                result.Session.ProcessId);

            await result.Session.WaitForExitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var refreshed = await _refreshCoordinator.RequestAsync(
                () => RefreshPlayedEntryAsync(selectedGame.GameFileId, cancellationToken), mayYieldToPending: true);
            cancellationToken.ThrowIfCancellationRequested();

            LaunchStatus = refreshed
                ? localization.Format("GameEndedUpdated", selectedGame.Title)
                : localization.Format("GameEndedRefreshFailed", selectedGame.Title);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            LaunchStatus = string.Empty;
            LaunchErrorMessage = exception is MissingLaunchDefinitionException missing
                ? localization.Get(missing.LocalizationKey) : exception.Message;
        }
        finally
        {
            IsLaunching = false;
            IsGameRunning = false;
        }
    }

    private async Task<bool> RefreshPlayedEntryAsync(int gameFileId, CancellationToken token)
    {
        int PreferredId() => SelectedGame.IsPlaceholder ? gameFileId : SelectedGame.GameFileId;
        if (!_isInitialized || !_catalog.Any(item => item.GameFileId == gameFileId))
            return await LoadCatalogCoreAsync(true, PreferredId(), token);

        LibraryCatalogEntry? entry;
        LibraryStatisticsData statistics;
        PersonalModData personal;
        try
        {
            var entryTask = libraryCatalog.LoadEntryAsync(gameFileId, token);
            var statisticsTask = Task.Run(() => nativeLibraryService.LoadStatisticsAsync(token), token);
            var personalTask = Task.Run(() => _features.LoadForGameAsync(gameFileId, token), token);
            await Task.WhenAll(entryTask, statisticsTask, personalTask);
            entry = await entryTask;
            statistics = await statisticsTask;
            personal = await personalTask;
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            System.Diagnostics.Trace.TraceWarning("Played entry refresh: {0}", error);
            return await LoadCatalogCoreAsync(true, PreferredId(), token);
        }
        if (entry is null) return await LoadCatalogCoreAsync(true, PreferredId(), token);
        token.ThrowIfCancellationRequested();

        var old = _catalog.First(item => item.GameFileId == gameFileId);
        var updated = old.Matches(entry) ? old : new LibraryItem(entry, localization)
        {
            IsFavorite = _favoriteGameFileIds.Contains(gameFileId),
            IsTrash = _trashGameFileIds.Contains(gameFileId),
        };
        updated.SetPersonalData(personal);
        _catalog = _catalog.Select(item => item.GameFileId == gameFileId ? updated : item).ToArray();
        _personalData = new Dictionary<int, PersonalModData>(_personalData) { [gameFileId] = personal };
        _statistics = statistics;
        ApplyFilter(PreferredId());
        if (_activeSection == LibrarySection.Home) RebuildHomeGroups();
        RebuildCollectionGroups();
        RebuildGeneratedMods();
        NotifyPersonalSelection();
        NotifyStatisticsChanged();
        await RebuildAchievementsAsync();
        return true;
    }

    private Task<bool> LoadCatalogAsync(
        bool forceRefresh,
        int? preferredGameFileId,
        CancellationToken cancellationToken,
        UserLibraryState? initialState = null,
        Action? catalogRead = null,
        LibrarySnapshot? startupSnapshot = null)
    {
        if (!forceRefresh && _isInitialized && !IsLoading) return Task.FromResult(true);
        return _refreshCoordinator.RequestAsync(() => LoadCatalogCoreAsync(forceRefresh, preferredGameFileId, cancellationToken, initialState, catalogRead, startupSnapshot));
    }

    private async Task<bool> LoadCatalogCoreAsync(
        bool forceRefresh,
        int? preferredGameFileId,
        CancellationToken cancellationToken,
        UserLibraryState? initialState = null,
        Action? catalogRead = null,
        LibrarySnapshot? startupSnapshot = null)
    {
        if (!forceRefresh && _isInitialized)
            return true;

        var previousCatalog = _catalog;
        var previousSummary = LibrarySummary;
        var hadLoadedCatalog = _isInitialized;
        var loadSucceeded = false;

        IsLoading = true;
        ErrorMessage = string.Empty;
        if (forceRefresh)
            LibrarySummary = localization.Get("Updating");

        try
        {
            var userState = await LoadLibraryMarksAsync(cancellationToken, initialState);
            if (!_isInitialized)
            {
                _groupIwadVersions = userState.GroupIwadVersions;
                OnPropertyChanged(nameof(GroupIwadVersions));
                _expandedVersionGroups = new(userState.ExpandedIwadVersionGroups ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
                _iwadGroupingOverrides = userState.IwadGroupingOverrides?.ToDictionary() ?? [];
            }
            _collectionArtworkPaths = new Dictionary<string, string>(
                userState.CollectionArtworkPaths,
                StringComparer.OrdinalIgnoreCase);
            _testedThemes = new HashSet<string>(
                userState.TestedThemes,
                StringComparer.OrdinalIgnoreCase);
            _originalIwadLaunches = userState.OriginalIwadLaunches;
            _importedCollectionCount = userState.ImportedCollectionCount;
            if (!_isInitialized)
            {
                _achievementNotificationsInitialized =
                    userState.AchievementNotificationsInitialized;
                _notifiedAchievementKeys = new HashSet<string>(
                    userState.NotifiedAchievementKeys,
                    StringComparer.Ordinal);
                _unseenAchievementKeys = new HashSet<string>(
                    userState.UnseenAchievementKeys,
                    StringComparer.Ordinal);
                _pendingAchievementPopups = userState.PendingAchievementPopups?.ToList() ?? [];
                NotifyAchievementBadgeChanged();
                _finishedGameFileIds = new HashSet<int>(userState.FinishedGameFileIds);
                await nativeLibraryService.MigrateFinishedStateAsync(
                    _finishedGameFileIds,
                    cancellationToken);
                if (_finishedGameFileIds.Count > 0)
                {
                    await userLibraryStateStore.UpdateAsync(
                        state => state with { FinishedGameFileIds = new HashSet<int>() },
                        cancellationToken);
                }
            }

            LibraryItem.ClearArtworkCache();
            var snapshot = startupSnapshot ?? await LibrarySnapshot.ReadAsync(libraryCatalog, nativeLibraryService,
                _features, schemaReady: initialState is not null, cancellationToken);
            catalogRead?.Invoke();
            var (result, statistics, personalData, trackingGameIds) = snapshot;
            _trackingGameIds = trackingGameIds;
            var existingItems = _catalog.ToDictionary(item => item.GameFileId);
            var sameLanguage = _catalogLanguage == localization.Language;
            _launchOptionsGameFileId = null;
            _catalog = result.Entries
                .Select(entry => sameLanguage && existingItems.TryGetValue(entry.GameFileId, out var existing)
                    && entry.GameFileId != preferredGameFileId && existing.Matches(entry)
                    ? existing : new LibraryItem(
                    entry,
                    localization,
                    _finishedGameFileIds.Contains(entry.GameFileId),
                    _favoriteGameFileIds.Contains(entry.GameFileId)))
                .ToArray();
            _personalData = personalData;
            NotifyPersonalSelection();
            foreach (var item in _catalog)
            {
                item.IsFavorite = _favoriteGameFileIds.Contains(item.GameFileId);
                item.IsTrash = _trashGameFileIds.Contains(item.GameFileId);
                item.SetPersonalData(personalData.GetValueOrDefault(item.GameFileId) ?? PersonalModData.Empty(item.GameFileId));
            }
            _finishedGameFileIds = _catalog
                .Where(game => game.IsFinished)
                .Select(game => game.GameFileId)
                .ToHashSet();
            _librarySourceName = Path.GetFileName(result.Source);
            _homeItemsPerGroup = result.HomeItemsPerGroup;
            _collectionNames = result.CollectionNames;
            ApplyFilter(preferredGameFileId);
            if (_activeSection == LibrarySection.Home)
                RebuildHomeGroups();
            RebuildCollectionGroups();
            RebuildGeneratedMods();
            _statistics = statistics;
            await RebuildAchievementsAsync();
            NotifyStatisticsChanged();
            _isInitialized = true;
            OnPropertyChanged(nameof(HomeEmptyVisibility));
            NotifyStatisticsChanged();
            _catalogLanguage = localization.Language;
            loadSucceeded = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (forceRefresh)
                LibrarySummary = previousSummary;
        }
        catch (Exception exception)
        {
            if (hadLoadedCatalog)
            {
                _catalog = previousCatalog;
                LibrarySummary = previousSummary;
                ErrorMessage = localization.Format("LibraryRefreshFailed", exception.Message);
            }
            else
            {
                _catalog = [];
                Games.Clear();
                SelectedGame = LibraryItem.Empty;
                ErrorMessage = exception.Message;
                LibrarySummary = localization.Get("NotAvailable");
                _isInitialized = true;
            }
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(EmptyStateVisibility));
        }

        return loadSucceeded;
    }

    private IEnumerable<LibraryItem> InCurrentSection(IEnumerable<LibraryItem> matches) =>
        _activeSection switch
        {
            LibrarySection.Favorites => matches.Where(
                game => _favoriteGameFileIds.Contains(game.GameFileId)),
            LibrarySection.Queue => matches.Where(game => _personalData.GetValueOrDefault(game.GameFileId)?.QueuePosition.HasValue == true),
            LibrarySection.Recent => matches
                .Where(game => game.LastPlayedAt.HasValue),
            LibrarySection.Downloads => matches.Where(
                game => game.IsDownloaded && game.Category == "Mod"),
            _ => matches,
        };

    private void ApplyFilter(int? preferredGameFileId = null)
    {
        foreach (var iwad in _catalog.Where(item => item.Category == "IWAD"))
            iwad.SetIwadVersionVisible(CanGroupIwadVersions);
        var currentGameFileId = preferredGameFileId
            ?? (SelectedGame.IsPlaceholder ? null : SelectedGame.GameFileId);
        var matches = InCurrentSection(VisibleCatalog());
        matches = _categoryFilter switch
        {
            LibraryCategoryFilter.Iwads => matches.Where(game => game.Category == "IWAD"),
            LibraryCategoryFilter.Mods => matches.Where(game => game.Category == "Mod"),
            LibraryCategoryFilter.Unplayed => matches.Where(game => game.MinutesPlayed == 0),
            _ => matches,
        };
        if (_collectionFilterTag is not null)
        {
            matches = matches.Where(game => game.Tags.Contains(
                _collectionFilterTag,
                StringComparer.OrdinalIgnoreCase));
        }
        _versionScope = matches.ToArray();
        matches = string.IsNullOrWhiteSpace(_searchText)
            ? _versionScope
            : _versionScope
                .Where(game =>
                    game.Title.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase)
                    || (game.Category == "IWAD" && (game.Version.Contains(_searchText, StringComparison.OrdinalIgnoreCase)
                        || game.Edition.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase)
                        || MatchesVersionPlacement(game, _searchText)))
                    || (game.CatalogEntry.ModVersionNumber is not null && game.DisplayVersion.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase))
                    || game.Subtitle.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase)
                    || game.Category.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase)
                    || game.Tags.Any(tag =>
                        tag.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase))
                    || game.FileName.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase));

        matches = _activeSection switch
        {
            LibrarySection.Queue => matches.OrderBy(game => _personalData.GetValueOrDefault(game.GameFileId)?.QueuePosition),
            LibrarySection.Recent => matches
                .OrderByDescending(game => game.LastPlayedAt)
                .ThenBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase),
            LibrarySection.Downloads => matches
                .OrderByDescending(game => game.DownloadedAt)
                .ThenByDescending(game => game.GameFileId)
                .ThenBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => ApplySelectedSort(matches),
        };
        var filteredGames = matches.ToArray();
        _filteredCount = filteredGames.Length;
        CollectionReconciler.Apply(Games, filteredGames);

        UpdateSectionSummary();

        SelectedGame = filteredGames.FirstOrDefault(game => game.GameFileId == currentGameFileId)
            ?? RetainSelectedVersion(currentGameFileId, filteredGames)
            ?? filteredGames.FirstOrDefault()
            ?? LibraryItem.Empty;
        RebuildVersionRows();

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyStateVisibility));
        NotifyEmptyStateChanged();
    }

    private void NotifyEmptyStateChanged()
    {
        OnPropertyChanged(nameof(EmptyStateMessage));
        OnPropertyChanged(nameof(EmptyStateActionText));
    }

    private IOrderedEnumerable<LibraryItem> ApplySelectedSort(
        IEnumerable<LibraryItem> matches) =>
        _sortOrder switch
        {
            LibrarySortOrder.Author => Order(
                matches, game => game.Author, StringComparer.CurrentCultureIgnoreCase),
            LibrarySortOrder.ReleaseDate => Order(matches, game => game.ReleaseDateAt),
            LibrarySortOrder.Maps => Order(matches, game => game.MapCount),
            LibrarySortOrder.Rating => Order(matches, game => game.RatingValue),
            LibrarySortOrder.Downloaded => Order(matches, game => game.DownloadedAt),
            LibrarySortOrder.SourcePort => Order(
                matches, game => game.SourcePort, StringComparer.CurrentCultureIgnoreCase),
            LibrarySortOrder.Finished => Order(matches, game => game.IsFinished),
            LibrarySortOrder.LastPlayed => Order(matches, game => game.LastPlayedAt),
            LibrarySortOrder.Playtime => Order(matches, game => game.MinutesPlayed),
            LibrarySortOrder.Year => Order(
                matches, game => game.Year, StringComparer.CurrentCultureIgnoreCase),
            _ => Order(matches, game => game.Title, StringComparer.CurrentCultureIgnoreCase),
        };

    private void RebuildHomeGroups(bool rotateFeatured = false)
    {
        var mods = VisibleCatalog().Where(game => game.Category == "Mod").ToArray();
        CanRotateHomeFeatured = mods.Length > 1;
        OnPropertyChanged(nameof(CanRotateHomeFeatured));
        var newest = mods
            .Where(game => game.ReleaseDateAt.HasValue)
            .OrderByDescending(game => game.ReleaseDateAt)
            .Take(_homeItemsPerGroup)
            .ToArray();
        var allFavorites = mods
            .Where(game => _favoriteGameFileIds.Contains(game.GameFileId))
            .OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var favorites = allFavorites
            .Take(_homeItemsPerGroup)
            .ToArray();
        var featuredId = FeaturedModSelector.Choose(
            allFavorites.Select(game => game.GameFileId).ToArray(),
            mods.Select(game => game.GameFileId).ToArray(),
            HomeHero.IsPlaceholder ? null : HomeHero.GameFileId, rotateFeatured);
        HomeHero = mods.FirstOrDefault(game => game.GameFileId == featuredId) ?? LibraryItem.Empty;
        HomeRecent = mods.Where(game => game.LastPlayedAt.HasValue)
            .OrderByDescending(game => game.LastPlayedAt)
            .ThenBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(4)
            .ToArray();

        var recommendations = mods
            .Where(game => game.GameFileId != HomeHero.GameFileId)
            .OrderBy(game => game.LastPlayedAt.HasValue || game.MinutesPlayed > 0)
            .ThenBy(_ => Random.Shared.Next())
            .Take(_homeItemsPerGroup)
            .ToArray();

        var games = mods
            .Where(game => game.BaseIwadFileName is not null)
            .GroupBy(game => game.BaseIwadFileName!, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(group => new LibraryGroup(
                group.Key,
                group.OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
                    .Take(_homeItemsPerGroup)
                    .ToArray(),
                displayTitle: group.Key.ToUpperInvariant()))
            .ToArray();
        HomeBrowse = new(recommendations, newest, favorites, games);
        OnPropertyChanged(nameof(HomeEmptyMessage));
        OnPropertyChanged(nameof(HomeEmptyActionText));
        UpdateSectionSummary();
    }

    internal void RotateHomeFeatured()
    {
        if (!CanRotateHomeFeatured) return;

        var previous = HomeHero;
        var alternatives = VisibleCatalog().Where(game => game.Category == "Mod" && game.GameFileId != previous.GameFileId).ToArray();
        var nextId = FeaturedModSelector.Choose(
            alternatives.Where(game => _favoriteGameFileIds.Contains(game.GameFileId)).Select(game => game.GameFileId).ToArray(),
            alternatives.Select(game => game.GameFileId).ToArray(), previous.GameFileId, rotate: true);
        if (alternatives.FirstOrDefault(game => game.GameFileId == nextId) is not { } next) return;

        HomeHero = next;
        if (HomeBrowse.Recommendations.Any(game => game.GameFileId == next.GameFileId))
            HomeBrowse = HomeBrowse with
            {
                Recommendations = HomeBrowse.Recommendations.Select(game => game.GameFileId == next.GameFileId ? previous : game).ToArray(),
            };
    }

    private void RebuildCollectionGroups()
    {
        var assignedNames = _catalog.SelectMany(game => game.Tags);
        var visible = VisibleCatalog();
        CollectionGroups = _collectionNames
            .Concat(assignedNames)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .Select(name =>
            {
                var items = ApplyCollectionSort(visible
                        .Where(game => game.Tags.Contains(
                            name,
                            StringComparer.OrdinalIgnoreCase)))
                    .ToArray();
                return new LibraryGroup(
                    name,
                    items,
                    localization.Format(
                        "CollectionProgressTooltip",
                        items.Count(item => item.IsFinished),
                        items.Length),
                    LoadCollectionArtwork(name),
                    name.Equals(ObsidianService.GeneratedCollectionName, StringComparison.OrdinalIgnoreCase)
                        ? GeneratedCollectionArtwork.Value
                        : null);
            })
            .ToArray();
        UpdateSectionSummary();
    }

    private IOrderedEnumerable<LibraryItem> ApplyCollectionSort(
        IEnumerable<LibraryItem> matches) =>
        _collectionSortOrder switch
        {
            LibrarySortOrder.Author => OrderCollection(
                matches, game => game.Author, StringComparer.CurrentCultureIgnoreCase),
            LibrarySortOrder.ReleaseDate => OrderCollection(
                matches, game => game.ReleaseDateAt),
            LibrarySortOrder.Maps => OrderCollection(matches, game => game.MapCount),
            LibrarySortOrder.Rating => OrderCollection(
                matches, game => game.RatingValue),
            LibrarySortOrder.Downloaded => OrderCollection(
                matches, game => game.DownloadedAt),
            LibrarySortOrder.SourcePort => OrderCollection(
                matches, game => game.SourcePort,
                StringComparer.CurrentCultureIgnoreCase),
            LibrarySortOrder.Finished => OrderCollection(
                matches, game => game.IsFinished),
            LibrarySortOrder.LastPlayed => OrderCollection(
                matches, game => game.LastPlayedAt),
            LibrarySortOrder.Playtime => OrderCollection(
                matches, game => game.MinutesPlayed),
            LibrarySortOrder.Year => OrderCollection(
                matches, game => game.Year, StringComparer.CurrentCultureIgnoreCase),
            _ => OrderCollection(
                matches, game => game.Title, StringComparer.CurrentCultureIgnoreCase),
        };

    internal BitmapImage? LoadCollectionArtwork(string collectionName, int decodePixelWidth = 1200)
    {
        if (!_collectionArtworkPaths.TryGetValue(collectionName, out var reference)
            || string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        try
        {
            var root = GetPortableRoot();
            var fullPath = Path.GetFullPath(
                Path.IsPathFullyQualified(reference)
                    ? reference
                    : Path.Combine(root, reference));
            if (!File.Exists(fullPath))
                return null;

            return new BitmapImage
            {
                DecodePixelWidth = decodePixelWidth,
                UriSource = new Uri(fullPath),
            };
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or IOException
            or NotSupportedException)
        {
            return null;
        }
    }

    private static string GetPortableRoot() => PortableInstallation.Root;

    private IOrderedEnumerable<LibraryItem> Order<TKey>(
        IEnumerable<LibraryItem> source,
        Func<LibraryItem, TKey> keySelector,
        IComparer<TKey>? comparer = null)
    {
        var ordered = _sortDescending
            ? source.OrderByDescending(keySelector, comparer)
            : source.OrderBy(keySelector, comparer);
        return ordered.ThenBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase);
    }

    private IOrderedEnumerable<LibraryItem> OrderCollection<TKey>(
        IEnumerable<LibraryItem> source,
        Func<LibraryItem, TKey> keySelector,
        IComparer<TKey>? comparer = null)
    {
        var ordered = _collectionSortDescending
            ? source.OrderByDescending(keySelector, comparer)
            : source.OrderBy(keySelector, comparer);
        return ordered.ThenBy(
            game => game.Title,
            StringComparer.CurrentCultureIgnoreCase);
    }

    private void NotifyLaunchStateChanged()
    {
        OnPropertyChanged(nameof(CanLaunch));
        OnPropertyChanged(nameof(CanRefreshModMetadata));
        OnPropertyChanged(nameof(CanLaunchWithOptions));
        OnPropertyChanged(nameof(LaunchButtonText));
        OnPropertyChanged(nameof(LaunchingVisibility));
    }

    private void NotifyStatisticsChanged()
    {
        OnPropertyChanged(nameof(TotalEntriesValue));
        OnPropertyChanged(nameof(TotalMapsValue));
        OnPropertyChanged(nameof(TotalPlayedHoursValue));
        OnPropertyChanged(nameof(PlayedEntriesValue));
        OnPropertyChanged(nameof(UnplayedEntriesValue));
        OnPropertyChanged(nameof(FinishedEntriesValue));
        OnPropertyChanged(nameof(IwadStatistics));
    }

    private async Task RebuildAchievementsAsync()
    {
        var sessions = _statistics.Sessions;
        var all = new List<AchievementItem>();
        var groups = new List<AchievementGroup>();
        void AddGroup(
            string key,
            string title,
            params AchievementItem[] items)
        {
            var legacyIndex = 0;
            var keyedItems = items
                .Select(item => item.Key.Length == 0 ? item with { Key = $"{key}.{++legacyIndex}" } : item)
                .ToArray();
            groups.Add(new AchievementGroup(title, keyedItems));
            all.AddRange(keyedItems);
        }
        AchievementItem Tier(
            string titleKey,
            string descriptionKey,
            string glyph,
            string artwork,
            int progress,
            int goal)
        {
            object displayGoal = goal >= 10_000 ? goal.ToString("N0") : goal;
            return new AchievementItem(localization.Format(titleKey, displayGoal),
                localization.Format(descriptionKey, displayGoal), glyph, progress, goal, Artwork: artwork);
        }

        IEnumerable<AchievementItem> ExtendedTiers(string key, string titleKey, string descriptionKey, string glyph,
            string artwork, int progress, params int[] goals) =>
            goals.Select(goal => Tier(titleKey, descriptionKey, glyph, artwork, progress, goal) with { Key = $"{key}.{goal}" });

        AddGroup(
            "exploration",
            localization.Get("AchievementGroupExploration"),
            [
            new AchievementItem(
                localization.Get("AchievementFirstRun"),
                localization.Get("AchievementFirstRunDescription"),
                "\uE768",
                _statistics.Played,
                1,
                Artwork: AchievementArtworkAssets.AccessCard),
            new AchievementItem(
                localization.Get("AchievementExplorer"),
                localization.Get("AchievementExplorerDescription"),
                "\uE7FC",
                sessions.Maps,
                25,
                Artwork: AchievementArtworkAssets.MapMonitor),
            new AchievementItem(
                localization.Get("AchievementSecretHunter"),
                localization.Get("AchievementSecretHunterDescription"),
                "\uE72A",
                sessions.Secrets,
                100,
                Artwork: AchievementArtworkAssets.SecretEye),
            Tier("AchievementHoursTier", "AchievementHoursTierDescription", "\uE823", AchievementArtworkAssets.Hourglass,
                _statistics.TotalMinutesPlayed / 60, 10),
            Tier("AchievementHoursTier", "AchievementHoursTierDescription", "\uE823", AchievementArtworkAssets.Hourglass,
                _statistics.TotalMinutesPlayed / 60, 20),
            Tier("AchievementHoursTier", "AchievementHoursTierDescription", "\uE823", AchievementArtworkAssets.Hourglass,
                _statistics.TotalMinutesPlayed / 60, 50),
            Tier("AchievementHoursTier", "AchievementHoursTierDescription", "\uE823", AchievementArtworkAssets.Hourglass,
                _statistics.TotalMinutesPlayed / 60, 100),
            ..ExtendedTiers("exploration.hours", "AchievementHoursTier", "AchievementHoursTierDescription", "\uE823",
                AchievementArtworkAssets.Hourglass, _statistics.TotalMinutesPlayed / 60, 250, 500, 1000),
            ]);

        AddGroup(
            "progress",
            localization.Get("AchievementGroupProgress"),
            [
            Tier("AchievementFinishedTier", "AchievementFinishedTierDescription", "\uE73E", AchievementArtworkAssets.ExitSign,
                _statistics.Finished, 10),
            Tier("AchievementFinishedTier", "AchievementFinishedTierDescription", "\uE73E", AchievementArtworkAssets.ExitSign,
                _statistics.Finished, 50),
            Tier("AchievementFinishedTier", "AchievementFinishedTierDescription", "\uE73E", AchievementArtworkAssets.ExitSign,
                _statistics.Finished, 100),
            ..ExtendedTiers("progress.finished", "AchievementFinishedTier", "AchievementFinishedTierDescription", "\uE73E",
                AchievementArtworkAssets.ExitSign, _statistics.Finished, 250, 500, 1000),
            new AchievementItem(
                localization.Get("AchievementAllSkills"),
                localization.Get("AchievementAllSkillsDescription"),
                "\uE7C1",
                sessions.DistinctSkills,
                5,
                Artwork: AchievementArtworkAssets.ArmoredTrooper),
            new AchievementItem(
                localization.Get("AchievementIwadCenturion"),
                localization.Get("AchievementIwadCenturionDescription"),
                "\uE768",
                _originalIwadLaunches,
                100,
                Artwork: AchievementArtworkAssets.Centurion),
            ]);

        AddGroup(
            "combat",
            localization.Get("AchievementGroupCombat"),
            [
            Tier("AchievementKillsTier", "AchievementKillsTierDescription", "\uE7BA", AchievementArtworkAssets.DefeatedEnemy,
                sessions.Kills, 500),
            Tier("AchievementKillsTier", "AchievementKillsTierDescription", "\uE7BA", AchievementArtworkAssets.DefeatedEnemy,
                sessions.Kills, 2000),
            Tier("AchievementKillsTier", "AchievementKillsTierDescription", "\uE7BA", AchievementArtworkAssets.DefeatedEnemy,
                sessions.Kills, 5000),
            Tier("AchievementKillsTier", "AchievementKillsTierDescription", "\uE7BA", AchievementArtworkAssets.DefeatedEnemy,
                sessions.Kills, 10000),
            ..ExtendedTiers("combat.kills", "AchievementKillsTier", "AchievementKillsTierDescription", "\uE7BA",
                AchievementArtworkAssets.DefeatedEnemy, sessions.Kills, 25000, 50000, 100000),
            Tier("AchievementItemsTier", "AchievementItemsTierDescription", "\uE8B7", AchievementArtworkAssets.PickupFlask,
                sessions.Items, 500),
            Tier("AchievementItemsTier", "AchievementItemsTierDescription", "\uE8B7", AchievementArtworkAssets.PickupFlask,
                sessions.Items, 2000),
            Tier("AchievementItemsTier", "AchievementItemsTierDescription", "\uE8B7", AchievementArtworkAssets.PickupFlask,
                sessions.Items, 5000),
            Tier("AchievementItemsTier", "AchievementItemsTierDescription", "\uE8B7", AchievementArtworkAssets.PickupFlask,
                sessions.Items, 10000),
            ..ExtendedTiers("combat.items", "AchievementItemsTier", "AchievementItemsTierDescription", "\uE8B7",
                AchievementArtworkAssets.PickupFlask, sessions.Items, 25000, 50000, 100000),
            ]);

        AddGroup(
            "library",
            localization.Get("AchievementGroupLibrary"),
            [
            Tier("AchievementLibraryTier", "AchievementLibraryTierDescription", "\uE8F1", AchievementArtworkAssets.SkullBook,
                _catalog.Count, 10),
            Tier("AchievementLibraryTier", "AchievementLibraryTierDescription", "\uE8F1", AchievementArtworkAssets.SkullBook,
                _catalog.Count, 25),
            Tier("AchievementLibraryTier", "AchievementLibraryTierDescription", "\uE8F1", AchievementArtworkAssets.SkullBook,
                _catalog.Count, 50),
            Tier("AchievementLibraryTier", "AchievementLibraryTierDescription", "\uE8F1", AchievementArtworkAssets.SkullBook,
                _catalog.Count, 100),
            ..ExtendedTiers("library.mods", "AchievementLibraryTier", "AchievementLibraryTierDescription", "\uE8F1",
                AchievementArtworkAssets.SkullBook, _catalog.Count, 250, 500, 1000),
            Tier("AchievementIdGamesTier", "AchievementIdGamesTierDescription", "\uE896", AchievementArtworkAssets.TeleportFog,
                _statistics.IdGamesDownloads, 10),
            Tier("AchievementIdGamesTier", "AchievementIdGamesTierDescription", "\uE896", AchievementArtworkAssets.TeleportFog,
                _statistics.IdGamesDownloads, 25),
            Tier("AchievementIdGamesTier", "AchievementIdGamesTierDescription", "\uE896", AchievementArtworkAssets.TeleportFog,
                _statistics.IdGamesDownloads, 50),
            Tier("AchievementIdGamesTier", "AchievementIdGamesTierDescription", "\uE896", AchievementArtworkAssets.TeleportFog,
                _statistics.IdGamesDownloads, 100),
            ..ExtendedTiers("library.downloads", "AchievementIdGamesTier", "AchievementIdGamesTierDescription", "\uE896",
                AchievementArtworkAssets.TeleportFog, _statistics.IdGamesDownloads, 250, 500, 1000),
            ]);

        AddGroup(
            "community",
            localization.Get("AchievementGroupCommunity"),
            new AchievementItem(
                localization.Get("AchievementThemes"),
                localization.Get("AchievementThemesDescription"),
                "\uE790",
                _testedThemes.Count,
                Math.Max(1, ThemeManager.GetAvailableThemes().Count),
                Artwork: AchievementArtworkAssets.ThemeExplorer),
            new AchievementItem(
                localization.Get("AchievementCollectionImported"),
                localization.Get("AchievementCollectionImportedDescription"),
                "\uE8B5",
                _importedCollectionCount,
                1,
                Artwork: AchievementArtworkAssets.HornedCyclops),
            new AchievementItem(
                localization.Get("AchievementFavorites"),
                localization.Get("AchievementFavoritesDescription"),
                "\uE734",
                _favoriteGameFileIds.Count,
                10,
                Artwork: AchievementArtworkAssets.SkullOrb));

        ReplaceItems(Achievements, all);
        ReplaceItems(AchievementGroups, groups);
        ReplaceItems(AchievementSummary, new[]
        {
            new StatisticCardItem(
                localization.Get("UnlockedAchievements"),
                $"{all.Count(item => item.IsUnlocked):N0} / {all.Count:N0}",
                "\uE73E",
                AchievementArtworkAssets.AccessCard),
            new StatisticCardItem(
                localization.Get("PlayedHours"),
                (_statistics.TotalMinutesPlayed / 60d).ToString("N1"),
                "\uE823",
                AchievementArtworkAssets.Hourglass),
            new StatisticCardItem(
                localization.Get("FinishedMods"),
                _statistics.Finished.ToString("N0"),
                "\uE7E7",
                AchievementArtworkAssets.ExitSign),
            new StatisticCardItem(
                localization.Get("CombatStats"),
                sessions.Kills.ToString("N0"),
                "\uE7BA",
                AchievementArtworkAssets.DefeatedEnemy),
            new StatisticCardItem(
                localization.Get("CollectedItems"),
                sessions.Items.ToString("N0"),
                "\uE719",
                AchievementArtworkAssets.PickupFlask),
            new StatisticCardItem(
                localization.Get("FoundSecrets"),
                sessions.Secrets.ToString("N0"),
                "\uE721",
                AchievementArtworkAssets.SecretEye),
        });
        UpdateSectionSummary();
        await ProcessAchievementUnlocksAsync(all);
        if (_pendingAchievementPopups.Count > 0)
        {
            foreach (var achievement in PendingAchievementOverlays())
                AchievementOverlayRequested?.Invoke(achievement);
        }
    }

    public void TriggerDebugAchievementNotification()
    {
        AchievementOverlayRequested?.Invoke(new AchievementItem(
            localization.Get("DebugAchievementTitle"),
            localization.Get("DebugAchievementDescription"),
            "\uE73E",
            1,
            1,
            "debug.notification"));
    }

    private async Task ProcessAchievementUnlocksAsync(
        IReadOnlyCollection<AchievementItem> achievements)
    {
        var unlocked = achievements
            .Where(item => item.IsUnlocked && item.Key.Length > 0)
            .ToArray();
        var stateChanged = false;
        if (!_achievementNotificationsInitialized)
        {
            _notifiedAchievementKeys.UnionWith(
                unlocked.Select(item => item.Key));
            _achievementNotificationsInitialized = true;
            stateChanged = true;
        }
        else
        {
            foreach (var achievement in unlocked)
            {
                if (!_notifiedAchievementKeys.Add(achievement.Key))
                    continue;
                _unseenAchievementKeys.Add(achievement.Key);
                if (!_pendingAchievementPopups.Contains(achievement.Key, StringComparer.Ordinal))
                    _pendingAchievementPopups.Add(achievement.Key);
                stateChanged = true;
            }
        }
        if (!stateChanged)
            return;
        NotifyAchievementBadgeChanged();
        await PersistAchievementNotificationStateAsync();
    }

    private IReadOnlyList<AchievementItem> PendingAchievementOverlays()
    {
        var unlocked = Achievements.Where(item => item.IsUnlocked && item.Key.Length > 0)
            .ToDictionary(item => item.Key, StringComparer.Ordinal);
        return _pendingAchievementPopups.Where(unlocked.ContainsKey).Select(key => unlocked[key]).ToArray();
    }

    internal Task AcknowledgeAchievementOverlayAsync(string key) => _pendingAchievementPopups.Remove(key)
        ? PersistAchievementNotificationStateAsync() : Task.CompletedTask;

    private void MarkAchievementNotificationsSeen()
    {
        if (_unseenAchievementKeys.Count == 0)
            return;
        _unseenAchievementKeys.Clear();
        NotifyAchievementBadgeChanged();
        _ = PersistAchievementNotificationStateAsync();
    }

    private void NotifyAchievementBadgeChanged()
    {
        OnPropertyChanged(nameof(UnseenAchievementCount));
        OnPropertyChanged(nameof(AchievementBadgeVisibility));
    }

    private async Task PersistAchievementNotificationStateAsync()
    {
        await _achievementStateGate.WaitAsync();
        try
        {
            await userLibraryStateStore.UpdateAsync(state => state with
            {
                AchievementNotificationsInitialized =
                    _achievementNotificationsInitialized,
                NotifiedAchievementKeys = new HashSet<string>(
                    _notifiedAchievementKeys,
                    StringComparer.Ordinal),
                UnseenAchievementKeys = new HashSet<string>(
                    _unseenAchievementKeys,
                    StringComparer.Ordinal),
                PendingAchievementPopups = _pendingAchievementPopups.ToArray(),
            });
        }
        catch
        {
            // A notification persistence failure must not interrupt the launcher.
        }
        finally
        {
            _achievementStateGate.Release();
        }
    }

    private void UpdateSectionSummary()
    {
        LibrarySummary = _activeSection switch
        {
            LibrarySection.Home => localization.Format(
                "HomeSummary",
                _catalog.Count(game => game.Category == "Mod"),
                _catalog.Count(game => game.Category == "Mod"
                    && game.MinutesPlayed == 0)),
            LibrarySection.Discover => localization.Format(
                "DiscoverSummary",
                DiscoverItems.Count),
            LibrarySection.Generate => localization.Get("GenerationReady"),
            LibrarySection.Multiplayer => localization.Get("MultiplayerSummary"),
            LibrarySection.Favorites => localization.Format(
                "FavoritesSummary",
                _filteredCount),
            LibrarySection.Recent => localization.Format(
                "RecentSummary",
                _filteredCount),
            LibrarySection.Downloads => localization.Format(
                "LatestSummary",
                _filteredCount),
            LibrarySection.Collections => localization.Format(
                "CollectionsSummary",
                CollectionGroups.Count,
                CollectionGroups.Sum(group => group.Items.Count)),
            LibrarySection.Achievements => localization.Format(
                "AchievementsSummary",
                Achievements.Count(item => item.IsUnlocked),
                Achievements.Count),
            LibrarySection.Debug => localization.Get("DebugSummary"),
            _ => _filteredCount == _catalog.Count
                ? localization.Format(
                    "Entries",
                    _catalog.Count,
                    _librarySourceName)
                : localization.Format(
                    "OfEntries",
                    _filteredCount,
                    _catalog.Count,
                    _librarySourceName),
        };
    }

    private void ResetLaunchOptions()
    {
        _launchOptionsGameFileId = null;
        SourcePortOptions.Clear();
        IwadOptions.Clear();
        MapOptions.Clear();
        SkillOptions.Clear();
        _selectedSourcePortOption = null;
        _selectedIwadOption = null;
        _selectedMapOption = null;
        _selectedSkillOption = null;
        OnPropertyChanged(nameof(SelectedSourcePortOption));
        OnPropertyChanged(nameof(SelectedIwadOption));
        OnPropertyChanged(nameof(SelectedMapOption));
        OnPropertyChanged(nameof(SelectedSkillOption));
        OnPropertyChanged(nameof(CanLaunchWithOptions));
    }

    private static void ReplaceItems<T>(
        ObservableCollection<T> target,
        IEnumerable<T> source)
    {
        target.Clear();
        foreach (var item in source)
            target.Add(item);
    }

    private static string GetInnermostMessage(Exception exception)
    {
        while (exception.InnerException is not null)
            exception = exception.InnerException;
        return exception.Message;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed record IdGamesBulkRefreshProgress(
    int Completed,
    int Total,
    string Title);

public sealed record IdGamesBulkRefreshResult(
    int Total,
    int Updated,
    int ArtworkImported,
    int Failed);

public sealed record HomeBrowseContent(
    IReadOnlyList<LibraryItem> Recommendations,
    IReadOnlyList<LibraryItem> Newest,
    IReadOnlyList<LibraryItem> Favorites,
    IReadOnlyList<LibraryGroup> Games);

public enum LibrarySection
{
    Multiplayer,
    Queue,
    Home,
    Library,
    Discover,
    Generate,
    Favorites,
    Recent,
    Downloads,
    Collections,
    Achievements,
    Debug,
}

public enum LibraryCategoryFilter
{
    All,
    Iwads,
    Mods,
    Unplayed,
}

public enum LibrarySortOrder
{
    Title,
    Author,
    ReleaseDate,
    Maps,
    Rating,
    Downloaded,
    SourcePort,
    Finished,
    LastPlayed,
    Playtime,
    Year,
}
