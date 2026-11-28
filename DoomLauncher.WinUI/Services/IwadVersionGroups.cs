namespace DoomLauncher.WinUI.Services;

// An empty override group means a standalone row. An absent override uses the catalog.
public sealed record IwadGroupingOverride(string Group, string VersionLabel = "");

internal static class IwadVersionGroups
{
    internal static bool Eligible(LibraryCatalogEntry entry) => entry.Category == "IWAD" && entry.VersionGroup.Length > 0;

    internal static LibraryCatalogEntry ApplyOverride(LibraryCatalogEntry entry, IwadGroupingOverride? placement)
    {
        if (entry.Category != "IWAD" || placement is null) return entry;
        var sameGroup = StringComparer.OrdinalIgnoreCase.Equals(entry.VersionGroup, placement.Group);
        return entry with
        {
            VersionGroup = placement.Group,
            ReleaseOrder = sameGroup ? entry.ReleaseOrder : null,
            GroupVersionLabel = placement.Group.Length == 0 ? ""
                : placement.VersionLabel.Length > 0 ? placement.VersionLabel : entry.GroupVersionLabel
        };
    }

    internal static IReadOnlyDictionary<string, LibraryCatalogEntry[]> Build(IEnumerable<LibraryCatalogEntry> entries)
        => entries.Where(Eligible).GroupBy(e => e.VersionGroup, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).ToDictionary(g => g.Key,
                g => g.OrderByDescending(e => e.ReleaseOrder)
                    .ThenByDescending(e => e.GroupVersionLabel, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.GameFileId).ToArray(), StringComparer.OrdinalIgnoreCase);
}
