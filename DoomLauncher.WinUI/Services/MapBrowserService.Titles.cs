using System.Globalization;
using System.Text.RegularExpressions;

namespace DoomLauncher.WinUI.Services;

public static partial class MapBrowserService
{
    private sealed class MapTitles
    {
        public const int MaximumBytes = 4 * 1024 * 1024;
        private readonly Dictionary<string, string> _definitions = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _readme = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _patch = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Regex NumberedSlot = Pattern("""^(?:MAP\d{1,3}|E\d+M\d+)$""");
        private static readonly Regex MapDeclaration = Pattern("""(?im)^\s*map[ \t]+(?:"(?<slot>[\w.-]+)"|(?<slot>[\w.-]+))[ \t]+(?:(?<lookup>lookup)[ \t]+)?(?:"(?<title>(?:\\.|[^"\r\n])*)"|(?<key>[\w$]+)[ \t]*(?=\r?$))""");
        private static readonly Regex MapBlock = Pattern("""(?ims)^\s*map[ \t]+(?:"(?<slot>[\w.-]+)"|(?<slot>[\w.-]+))\s*\{[^}]*?\blevelname\s*=\s*"(?<title>(?:\\.|[^"\r\n])*)\x22""");
        private static readonly Regex EternityMap = Pattern("""(?im)^\s*\[(?<slot>[\w.-]+)\][^\[\]]*?\blevelname[ \t]*=[ \t]*(?<title>[^\r\n]+)""");
        private static readonly Regex Include = Pattern("""(?im)^\s*include\s+"(?<path>[^"\r\n]+)"\s*;?""");
        private static readonly Regex Comments = Pattern("""(?s)"(?:\\.|[^"\\])*"|//[^\r\n]*|/\*.*?\*/""");
        private static readonly Regex Strings = Pattern("""(?m)^\s*(?<key>[\w]+)[ \t]*=[ \t]*"(?<value>(?:\\.|[^"\r\n])*)"\s*;""");
        private static readonly Regex LanguageSection = Pattern("""(?m)^\s*\[(?<language>[^\]\r\n]+)\]""");
        private static readonly Regex PatchStrings = Pattern("""(?im)^\s*(?<key>(?:HUSTR_|[A-Z]HUSTR_)(?:E\d+M\d+|\d+))[ \t]*=[ \t]*(?<value>[^\r\n]+)""");
        private static readonly Regex ReadmeTitles = Pattern("""(?im)^[ \t]*(?<slot>MAP[ \t]*\d{1,3}|E\d+M\d+)[ \t]*[:-][ \t]*(?<title>"[^"\r\n]+"|[^\r\n]+)""");
        private static Regex Pattern(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

        public static bool IsNumberedSlot(string name) => NumberedSlot.IsMatch(name);

        public static bool IsMetadata(string name)
        {
            var upper = name.ToUpperInvariant();
            var basename = Path.GetFileNameWithoutExtension(upper);
            return upper.StartsWith("LANGUAGE.", StringComparison.Ordinal) ||
                upper is "LANGUAGE" or "MAPINFO" or "ZMAPINFO" or "UMAPINFO" or "EMAPINFO" or "DEHACKED" or "BEX" ||
                basename is "MAPINFO" or "ZMAPINFO" or "UMAPINFO" or "EMAPINFO" ||
                Path.GetExtension(upper) is ".DEH" or ".BEX";
        }

        public string? Resolve(string slot)
        {
            if (_definitions.TryGetValue(slot, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                if (!value.StartsWith('$'))
                    return value;
                if (_strings.TryGetValue(value[1..], out var resolved))
                    return resolved;
            }
            return _patch.GetValueOrDefault(slot) ?? _readme.GetValueOrDefault(slot);
        }

        public IReadOnlyList<string> Read(string name, string text, bool included = false)
        {
            try
            {
                var upper = name.ToUpperInvariant();
                var basename = Path.GetFileNameWithoutExtension(upper);
                if (upper == "LANGUAGE" || upper.StartsWith("LANGUAGE.", StringComparison.Ordinal))
                {
                    ReadLanguage(StripComments(text));
                }
                else if (upper is "DEHACKED" or "BEX" || Path.GetExtension(upper) is ".DEH" or ".BEX")
                {
                    foreach (Match match in PatchStrings.Matches(text))
                    {
                        var key = match.Groups["key"].Value;
                        var slot = NormalizeSlot(key[(key.IndexOf('_') + 1)..]);
                        var value = Clean(match.Groups["value"].Value, slot);
                        if (value.Length > 0)
                            _patch[slot] = value;
                    }
                }
                else if (included || upper is "MAPINFO" or "ZMAPINFO" or "UMAPINFO" or "EMAPINFO" ||
                    basename is "MAPINFO" or "ZMAPINFO" or "UMAPINFO" or "EMAPINFO" || upper.StartsWith("MAPINFO.", StringComparison.Ordinal))
                {
                    return ReadMapInfo(StripComments(text));
                }
                else if (upper.EndsWith(".TXT", StringComparison.Ordinal))
                {
                    foreach (Match match in ReadmeTitles.Matches(text))
                    {
                        var slot = NormalizeSlot(match.Groups["slot"].Value);
                        var value = match.Groups["title"].Value;
                        if (!value.StartsWith('"'))
                            value = value.Split(["    ", " by ", " | ", "\t"], 2, StringSplitOptions.None)[0];
                        value = Clean(value, slot);
                        if (value.Length is > 1 and <= 120 && value.Any(char.IsLetter))
                            _readme.TryAdd(slot, value);
                    }
                }
            }
            catch (RegexMatchTimeoutException)
            {
                System.Diagnostics.Trace.TraceWarning("Map title metadata timed out: {0}", name);
            }
            return [];
        }

        public IReadOnlyList<string> ReadMapInfo(string text)
        {
            foreach (Match match in MapDeclaration.Matches(text))
            {
                var slot = NormalizeSlot(match.Groups["slot"].Value);
                var value = match.Groups["title"].Success ? match.Groups["title"].Value : match.Groups["key"].Value;
                if (value.Length > 0)
                    _definitions[slot] = match.Groups["lookup"].Success ? "$" + value.TrimStart('$') : Clean(value, slot);
            }
            foreach (var pattern in new[] { MapBlock, EternityMap })
            {
                foreach (Match match in pattern.Matches(text))
                {
                    var slot = NormalizeSlot(match.Groups["slot"].Value);
                    _definitions[slot] = Clean(match.Groups["title"].Value, slot);
                }
            }
            return Include.Matches(text).Select(match => NormalizePath(match.Groups["path"].Value)).ToArray();
        }

        private void ReadLanguage(string text)
        {
            var sections = LanguageSection.Matches(text);
            AddStrings(sections.Count == 0 ? text : text[..sections[0].Index]);
            for (var index = 0; index < sections.Count; index++)
            {
                var section = sections[index];
                var languages = section.Groups["language"].Value.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (languages.Any(language => language.Equals("default", StringComparison.OrdinalIgnoreCase) ||
                    language.StartsWith("en", StringComparison.OrdinalIgnoreCase) || language == "*"))
                {
                    var end = index + 1 < sections.Count ? sections[index + 1].Index : text.Length;
                    AddStrings(text[(section.Index + section.Length)..end]);
                }
            }
        }

        private void AddStrings(string text)
        {
            foreach (Match match in Strings.Matches(text))
                _strings.TryAdd(match.Groups["key"].Value, match.Groups["value"].Value.Replace("\\\"", "\"", StringComparison.Ordinal));
        }

        private static string StripComments(string text) => Comments.Replace(text,
            match => match.Value.StartsWith('"') ? match.Value : "\n");

        private static string NormalizeSlot(string slot)
        {
            slot = slot.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
            return int.TryParse(slot, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? "MAP" + number.ToString("D2", CultureInfo.InvariantCulture) : slot;
        }

        private static string Clean(string value, string slot)
        {
            value = value.Trim().Trim('"').Replace("\\\"", "\"", StringComparison.Ordinal);
            return value.StartsWith(slot + ":", StringComparison.OrdinalIgnoreCase)
                ? value[(slot.Length + 1)..].Trim()
                : value;
        }
    }
}
