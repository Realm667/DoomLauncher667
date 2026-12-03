using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;

namespace DoomLauncher.WinUI.Models;

public sealed partial class LibraryItem
{
    internal LibraryCatalogEntry CatalogEntry => _entry!;
    public string VersionGroupKey { get; } = "";
    public int? ReleaseOrder { get; }
    public LibraryItem? VersionGroupTarget { get; private set; }
    public bool IsVersionGroup => VersionGroupTarget is not null;
    public IReadOnlyList<LibraryItem> VersionMembers { get; private set; } = [];
    public bool VersionsExpanded { get; private set; }
    internal int MatchingVersionCount { get; private set; }
    public Visibility VersionToggleVisibility => IsVersionGroup ? Visibility.Visible : Visibility.Collapsed;
    public string VersionChevron => VersionsExpanded ? "\uE70D" : "\uE76C";
    public string VersionToggleLabel => _localization?.Get(VersionsExpanded ? "CollapseVersions" : "ExpandVersions") ?? "";
    public string VersionGroupSummary { get; private set; } = "";
    public string SelectedVersionLabel { get; private set; } = "";
    private string? _listVersionLabel;
    private string? _listTitle;
    private bool _isVisibleVersionMember;
    private bool _isLastVisibleVersion;
    public string LibraryListTitle => _listTitle ?? Title;
    internal bool IsManuallyGroupedMod => _entry?.ModVersionGroupId?.StartsWith(SqliteNativeLibraryService.ManualModGroupPrefix, StringComparison.Ordinal) == true;

    public string DisplayVersion => _listVersionLabel
        ?? (_entry?.ModVersionNumber is { } number ? IsManuallyGroupedMod ? Path.GetFileName(FileName) : _localization!.Format("ModVersionNumber", number)
            : IwadVersionDetector.DisplayVersion(Edition, Version, _entry?.BaseVersion ?? ""));
    public bool IsVisibleVersionMember => _isVisibleVersionMember;
    public Visibility VersionBranchContinuationVisibility => _isLastVisibleVersion ? Visibility.Collapsed : Visibility.Visible;

    internal LibraryItem CreateVersionHeader(LibraryCatalogEntry placement) =>
        new(placement with { Title = placement.Category == "Mod" ? placement.Title : placement.VersionGroup }, _localization!, isVersionHeader: true)
    { VersionGroupTarget = this };

    internal void SetVisibleVersionMember(bool member, bool last = false)
    {
        if (_isVisibleVersionMember != member)
        {
            _isVisibleVersionMember = member;
            OnPropertyChanged(nameof(IsVisibleVersionMember));
        }
        if (_isLastVisibleVersion != last)
        {
            _isLastVisibleVersion = last;
            OnPropertyChanged(nameof(VersionBranchContinuationVisibility));
        }
    }

    internal void SetListVersion(string? label, string? title = null)
    {
        if (_listVersionLabel == label && _listTitle == title) return;
        _listVersionLabel = label;
        _listTitle = title;
        OnPropertyChanged(nameof(LibraryListTitle));
        OnPropertyChanged(nameof(InlineVersion));
        OnPropertyChanged(nameof(LibraryTitleToolTip));
    }

    internal void UpdateVersionHeader(IReadOnlyList<LibraryItem> members, int matches, bool expanded, LibraryItem selected)
    {
        IsFavorite = VersionGroupTarget!.IsFavorite;
        IsFinished = VersionGroupTarget.IsFinished;
        IsTrash = VersionGroupTarget.IsTrash;
        if (VersionGroupTarget._personal is not null) SetPersonalData(VersionGroupTarget._personal);
        VersionMembers = members; MatchingVersionCount = matches;
        if (VersionsExpanded != expanded)
        {
            VersionsExpanded = expanded;
            OnPropertyChanged(nameof(VersionsExpanded));
        }
        VersionGroupSummary = "  · " + _localization!.Format(matches == members.Count ? "VersionCount" : "MatchingVersionCount", matches, members.Count);
        SelectedVersionLabel = members.Contains(selected) && !ReferenceEquals(selected, VersionGroupTarget) && !expanded
            ? _localization.Format("SelectedVersion", selected.DisplayVersion.Length > 0 ? selected.DisplayVersion : selected.Title) : "";
        SetIwadVersionVisible(true);
        foreach (var property in new[] { nameof(VersionChevron), nameof(VersionToggleLabel), nameof(VersionGroupSummary), nameof(SelectedVersionLabel), nameof(LibraryTitleToolTip) })
            OnPropertyChanged(property);
    }
}
