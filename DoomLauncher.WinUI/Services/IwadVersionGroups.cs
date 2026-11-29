using System.Text.RegularExpressions;

namespace DoomLauncher.WinUI.Services;

// An empty override group means a standalone row. An absent override uses the catalog.
public sealed record IwadGroupingOverride(string Group, string VersionLabel = "");

internal static class IwadVersionGroups
{
    private static readonly Regex VersionPrefix = new(
        @"^(?:(?<teaser>Teaser)\s+)?v?(?<number>[0-9]+(?:\.[0-9]+){1,3})\s*(?<suffix>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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
                g => g.OrderByDescending(VersionKey)
                    .ThenByDescending(e => e.ReleaseOrder)
                    .ThenBy(e => e.GroupVersionLabel, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.GameFileId).ToArray(), StringComparer.OrdinalIgnoreCase);

    private static (Version? Number, int Stage, int Revision) VersionKey(LibraryCatalogEntry entry)
    {
        var release = VersionPrefix.Match(entry.GroupVersionLabel);
        if (!release.Success && entry.BaseVersion.Length == 0)
            release = VersionPrefix.Match(IwadVersionDetector.DisplayVersion(entry.Edition, entry.Version));
        if (!release.Success)
            return default;

        var number = release.Groups["number"].Value;
        var parts = number.Split('.');
        // Original Doom used decimal-style revisions (1.25, 1.666, 1.7).
        if (parts.Length == 2 && IsClassicDoom(entry.VersionGroup))
            number = parts[0] + "." + parts[1].PadRight(3, '0');
        if (!Version.TryParse(number, out var version))
            return default;
        if (release.Groups["teaser"].Success)
            return (version, -3, 0);

        var suffix = release.Groups["suffix"].Value.ToLowerInvariant();
        if (suffix.StartsWith("alpha", StringComparison.Ordinal))
            return (version, -3, 0);
        if (suffix.StartsWith("beta", StringComparison.Ordinal))
            return (version, -2, 0);
        if (suffix.StartsWith("rc", StringComparison.Ordinal) || suffix.StartsWith("-rc", StringComparison.Ordinal))
            return (version, -1, 0);
        if (suffix.StartsWith("-r", StringComparison.Ordinal) && int.TryParse(suffix.AsSpan(2), out var revision))
            return (version, 0, revision);
        return (version, 0, suffix.Length == 1 && char.IsAsciiLetter(suffix[0]) ? suffix[0] - 'a' + 1 : 0);
    }

    private static bool IsClassicDoom(string group) =>
        group.Equals("Doom II", StringComparison.OrdinalIgnoreCase)
        || group.Equals("Doom Registered", StringComparison.OrdinalIgnoreCase)
        || group.Equals("Doom Shareware", StringComparison.OrdinalIgnoreCase);
}
