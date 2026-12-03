using System.Collections.ObjectModel;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;

namespace DoomLauncher.WinUI.ViewModels;

public sealed partial class MainViewModel
{
    public ObservableCollection<LibraryItem> ListRows { get; } = new ReconciledCollection<LibraryItem>();
    private bool _groupIwadVersions = true;
    private bool _versionListMode = true;
    public void SetVersionListMode(bool isList) { _versionListMode = isList; OnPropertyChanged(nameof(VersionGroupingVisibility)); }
    private HashSet<string> _expandedVersionGroups = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<int, IwadGroupingOverride> _iwadGroupingOverrides = [];
    private IReadOnlyList<LibraryItem> _versionScope = [];
    private readonly Dictionary<string, LibraryItem> _versionHeaders = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _versionStateGate = new(1, 1);
    private string _lastVersionQuery = "";
    private readonly HashSet<string> _searchCollapsedGroups = new(StringComparer.OrdinalIgnoreCase);
    public event Action? VersionPreferencesChanged;
    public UserLibraryState WithVersionPreferences(UserLibraryState state) => state with
    {
        GroupIwadVersions = _groupIwadVersions,
        ExpandedIwadVersionGroups = new HashSet<string>(_expandedVersionGroups, StringComparer.OrdinalIgnoreCase),
        IwadGroupingOverrides = new Dictionary<int, IwadGroupingOverride>(_iwadGroupingOverrides)
    };
    public bool GroupIwadVersions => _groupIwadVersions;
    private bool CanGroupIwadVersions => _activeSection == LibrarySection.Library && _collectionFilterTag is null
        && _categoryFilter is LibraryCategoryFilter.All or LibraryCategoryFilter.Iwads or LibraryCategoryFilter.Unplayed;
    private bool CanGroupModVersions => _activeSection == LibrarySection.Library && _collectionFilterTag is null
        && _categoryFilter is LibraryCategoryFilter.All or LibraryCategoryFilter.Mods or LibraryCategoryFilter.Unplayed;
    private bool IwadGroupingActive => _groupIwadVersions && CanGroupIwadVersions;
    public bool VersionGroupingActive => IwadGroupingActive || CanGroupModVersions;
    public Visibility VersionGroupingVisibility => _versionListMode && CanGroupIwadVersions ? Visibility.Visible : Visibility.Collapsed;
    public LibraryItem SelectedListRow => ListRows.FirstOrDefault(row => ReferenceEquals(row, SelectedGame))
        ?? ListRows.FirstOrDefault(row => row.VersionMembers.Contains(SelectedGame)) ?? LibraryItem.Empty;

    internal IwadGroupingOverride? GetIwadGroupingOverride(int id) => _iwadGroupingOverrides.GetValueOrDefault(id);

    internal IReadOnlyList<string> GetIwadGroupNames() => _catalog.Where(item => item.Category == "IWAD")
        .Select(item => VersionPlacement(item).VersionGroup).Where(group => group.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal async Task SaveIwadGroupingAsync(int gameFileId, IwadGroupingOverride? placement)
    {
        if (!_catalog.Any(item => item.GameFileId == gameFileId && item.Category == "IWAD"))
            throw new InvalidOperationException(localization.Get("SelectEntry"));
        await _versionStateGate.WaitAsync();
        try
        {
            var updated = new Dictionary<int, IwadGroupingOverride>(_iwadGroupingOverrides);
            if (placement is null) updated.Remove(gameFileId);
            else updated[gameFileId] = placement;
            await userLibraryStateStore.UpdateAsync(saved => WithVersionPreferences(saved) with { IwadGroupingOverrides = updated });
            _iwadGroupingOverrides = updated;
        }
        finally { _versionStateGate.Release(); }
        _launchOptionsGameFileId = null;
        VersionPreferencesChanged?.Invoke();
        ApplyFilter(gameFileId);
    }

    private LibraryCatalogEntry VersionPlacement(LibraryItem item) =>
        IwadVersionGroups.ApplyOverride(item.CatalogEntry, GetIwadGroupingOverride(item.GameFileId));

    private static LibraryCatalogEntry ModVersionPlacement(LibraryItem item) => item.CatalogEntry with
    {
        VersionGroup = "mod:" + item.CatalogEntry.ModVersionGroupId,
        GroupVersionLabel = item.IsManuallyGroupedMod ? string.Empty : item.DisplayVersion,
    };

    internal async Task SetManualModGroupAsync(int gameId, int? olderGameId, CancellationToken token)
    {
        await nativeLibraryService.SetManualModGroupAsync(gameId, olderGameId, token);
        await LoadCatalogAsync(true, gameId, token);
    }

    internal async Task<LibraryItem?> UpdateModArchiveAsync(int id, string path, bool keepOldVersion,
        IProgress<double> progress, CancellationToken token)
    {
        var result = await nativeLibraryService.UpdateModArchiveAsync(id, path, keepOldVersion, progress, token);
        await LoadCatalogAsync(true, result.GameFileId, CancellationToken.None);
        return _catalog.FirstOrDefault(item => item.GameFileId == result.GameFileId);
    }

    internal IReadOnlySet<int> OlderLaunchIwads(IEnumerable<int?> availableIwadIds)
    {
        var available = availableIwadIds.OfType<int>().ToHashSet();
        var entries = _catalog.Where(item => item.CatalogEntry.OwnIwadId is { } id && available.Contains(id))
            .Select(VersionPlacement);
        return IwadVersionGroups.Build(entries).Values.SelectMany(group => group.Skip(1))
            .Select(entry => entry.OwnIwadId!.Value).ToHashSet();
    }

    internal IReadOnlyList<NativeChoice> ModIwadChoices(IReadOnlyList<NativeChoice> choices, int? assignedIwadId)
    {
        var older = OlderLaunchIwads(choices.Select(choice => choice.Id));
        var currentChoices = choices.Where(choice => choice.Id is not { } id || !older.Contains(id));
        if (assignedIwadId is { } assigned && older.Contains(assigned))
            currentChoices = currentChoices.Prepend(new NativeChoice(assigned, localization.Get("KeepExisting")));
        return currentChoices.ToArray();
    }

    private bool MatchesVersionPlacement(LibraryItem item, string query)
    {
        var placement = VersionPlacement(item);
        return placement.VersionGroup.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || IwadVersionDetector.DisplayTitle(placement.VersionGroup).Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || placement.GroupVersionLabel.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || placement.BaseVersion.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private LibraryItem? RetainSelectedVersion(int? gameFileId, IReadOnlyList<LibraryItem> matches)
    {
        if (!VersionGroupingActive || string.IsNullOrWhiteSpace(_searchText))
            return null;
        var selected = _versionScope.FirstOrDefault(game => game.GameFileId == gameFileId);
        if (selected is null) return null;
        if (selected.Category == "Mod" && CanGroupModVersions && selected.CatalogEntry.ModVersionGroupId is { } modGroup)
            return matches.Any(item => item.CatalogEntry.ModVersionGroupId == modGroup) ? selected : null;
        if (selected.Category != "IWAD" || !IwadGroupingActive) return null;
        var key = VersionPlacement(selected).VersionGroup;
        return key.Length > 0 && matches.Any(item => item.Category == "IWAD"
            && StringComparer.OrdinalIgnoreCase.Equals(VersionPlacement(item).VersionGroup, key)) ? selected : null;
    }

    public async Task SetVersionGroupingAsync(bool enabled)
    {
        _groupIwadVersions = enabled; RebuildVersionRows();
        VersionPreferencesChanged?.Invoke();
        OnPropertyChanged(nameof(GroupIwadVersions));
        await SaveVersionStateAsync();
    }

    public async Task ToggleVersionGroupAsync(LibraryItem row, bool? expanded = null)
    {
        if (!row.IsVersionGroup) return;
        if (!string.IsNullOrWhiteSpace(_searchText))
        {
            if (expanded ?? !row.VersionsExpanded) _searchCollapsedGroups.Remove(row.VersionGroupKey);
            else _searchCollapsedGroups.Add(row.VersionGroupKey);
            RebuildVersionRows(); return;
        }
        if (expanded ?? !row.VersionsExpanded) _expandedVersionGroups.Add(row.VersionGroupKey);
        else _expandedVersionGroups.Remove(row.VersionGroupKey);
        VersionPreferencesChanged?.Invoke();
        RebuildVersionRows(); await SaveVersionStateAsync();
    }

    private async Task SaveVersionStateAsync()
    {
        await _versionStateGate.WaitAsync();
        try
        {
            await userLibraryStateStore.UpdateAsync(WithVersionPreferences);
        }
        finally { _versionStateGate.Release(); }
    }

    private void UpdateVersionSelection()
    {
        foreach (var header in _versionHeaders.Values)
            header.UpdateVersionHeader(header.VersionMembers, header.MatchingVersionCount,
                header.VersionsExpanded, SelectedGame);
        OnPropertyChanged(nameof(LaunchButtonText));
    }

    private void RebuildVersionRows()
    {
        OnPropertyChanged(nameof(VersionGroupingVisibility));
        if (!IwadGroupingActive)
        {
            foreach (var item in _catalog.Where(item => item.Category == "IWAD"))
            {
                item.SetListVersion(null);
                item.SetVisibleVersionMember(false);
            }
        }
        if (!CanGroupModVersions)
            foreach (var item in _catalog.Where(item => item.CatalogEntry.ModVersionGroupId is not null))
                item.SetVisibleVersionMember(false);
        if (!VersionGroupingActive)
        {
            OnPropertyChanged(nameof(LaunchButtonText));
            CollectionReconciler.Apply(ListRows, Games.ToArray());
            return;
        }
        var byId = _versionScope.Where(item => (IwadGroupingActive && item.Category == "IWAD")
            || (CanGroupModVersions && item.Category == "Mod" && item.CatalogEntry.ModVersionGroupId is not null))
            .ToDictionary(item => item.GameFileId);
        var placements = byId.Values.Select(item => item.Category == "IWAD" ? VersionPlacement(item) : ModVersionPlacement(item))
            .ToDictionary(entry => entry.GameFileId);
        var groups = new Dictionary<string, LibraryCatalogEntry[]>(IwadVersionGroups.Build(placements.Values), StringComparer.OrdinalIgnoreCase);
        foreach (var group in placements.Values.Where(entry => entry.Category == "Mod").GroupBy(entry => entry.VersionGroup))
        {
            var members = group.OrderByDescending(entry => entry.ModVersionNumber).ToArray();
            if (members.Length > 1) groups.Add(group.Key, members);
        }
        if (_lastVersionQuery != _searchText) { _searchCollapsedGroups.Clear(); _lastVersionQuery = _searchText; }
        foreach (var key in _versionHeaders.Keys.Where(key => !groups.ContainsKey(key)).ToArray()) _versionHeaders.Remove(key);
        foreach (var item in byId.Values.Where(item => item.Category == "IWAD"))
        {
            var placement = placements[item.GameFileId];
            var hasLabel = placement.GroupVersionLabel.Length > 0;
            var catalogTitle = placement.VersionGroup == "The Ultimate Doom"
                || StringComparer.OrdinalIgnoreCase.Equals(item.CatalogEntry.Title, item.Edition);
            item.SetListVersion(hasLabel ? IwadVersionDetector.WithBaseVersion(placement.GroupVersionLabel, placement.BaseVersion) : null,
                hasLabel && catalogTitle && placement.VersionGroup.Length > 0
                    && item.CatalogEntry.VersionGroup == placement.VersionGroup
                    ? IwadVersionDetector.DisplayTitle(placement.VersionGroup, groupHeader: true) : null);
        }
        OnPropertyChanged(nameof(LaunchButtonText));
        if (groups.Count == 0)
        {
            foreach (var item in byId.Values) item.SetVisibleVersionMember(false);
            CollectionReconciler.Apply(ListRows, Games.ToArray());
            return;
        }
        var visibleIds = Games.Select(g => g.GameFileId).ToHashSet();
        var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var units = new List<LibraryItem>();
        var children = new Dictionary<LibraryItem,LibraryItem[]>();
        foreach (var item in Games)
        {
            if (!placements.TryGetValue(item.GameFileId, out var placement)
                || !groups.TryGetValue(placement.VersionGroup, out var definitions))
            { units.Add(item); continue; }
            var key = placement.VersionGroup;
            if (!emitted.Add(key)) continue;
            var members = definitions.Select(entry => byId[entry.GameFileId]).ToArray();
            var latest = members[0];
            var representative = definitions[0];
            var releaseLabel = representative.GroupVersionLabel.Length > 0 ? representative.GroupVersionLabel : latest.Version;
            var label = representative.BaseVersion.Length == 0 ? releaseLabel
                : IwadVersionDetector.WithBaseVersion(representative.GroupVersionLabel, representative.BaseVersion);
            if (!_versionHeaders.TryGetValue(key, out var header) || !ReferenceEquals(header.VersionGroupTarget, latest))
                _versionHeaders[key] = header = latest.CreateVersionHeader(representative);
            header.SetListVersion(label);
            var matches = members.Where(g => visibleIds.Contains(g.GameFileId)).ToArray();
            var expanded = !string.IsNullOrWhiteSpace(_searchText) ? !_searchCollapsedGroups.Contains(key) : _expandedVersionGroups.Contains(key);
            header.UpdateVersionHeader(members, matches.Length, expanded, SelectedGame); units.Add(header);
            if (expanded) children[header] = matches;
        }
        var rows = new List<LibraryItem>();
        var visibleMembers = new HashSet<LibraryItem>();
        var groupEnds = new HashSet<LibraryItem>();
        foreach (var unit in ApplySelectedSort(units))
        {
            rows.Add(unit);
            if (children.TryGetValue(unit, out var members) && members.Length > 0)
            {
                rows.AddRange(members);
                visibleMembers.UnionWith(members);
                groupEnds.Add(members[^1]);
            }
        }
        foreach (var item in byId.Values)
            item.SetVisibleVersionMember(visibleMembers.Contains(item), groupEnds.Contains(item));
        CollectionReconciler.Apply(ListRows, rows);
    }
}
