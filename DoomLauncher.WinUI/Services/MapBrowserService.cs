using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace DoomLauncher.WinUI.Services;

public readonly record struct MapVertex(double X, double Y);
public readonly record struct MapLine(int Start, int End, bool TwoSided);
public sealed record MapDocument(string Name, string Title, string ArchiveEntry, string Format,
    IReadOnlyList<MapVertex> Vertices, IReadOnlyList<MapLine> Lines, int Things, int Sectors,
    int? StandardMonsters, int? StandardItems, int? Secrets)
{
    public string Label => Name == Title ? Name : $"{Name} · {Title}";
}

public sealed record MapBrowserResult(IReadOnlyList<MapDocument> Maps, IReadOnlyList<string> Warnings);

public static partial class MapBrowserService
{
    private const long MaximumEntryBytes = 8L * 1024 * 1024 * 1024;
    private const long MaximumExpandedBytes = 16L * 1024 * 1024 * 1024;
    private const int MemoryEntryBytes = 16 * 1024 * 1024;
    private const int MaximumLumpBytes = 128 * 1024 * 1024;
    private static readonly HashSet<int> DoomMonsters = [7, 9, 16, 58, 64, 65, 66, 67, 68, 69, 71, 72, 84, 88, 3001, 3002, 3003, 3004, 3005, 3006];
    private static readonly HashSet<int> DoomItems = [5, 6, 13, 17, 38, 39, 40, 82, 83, 2001, 2002, 2003, 2004, 2005, 2006, 2007, 2008, 2010, 2011, 2012, 2013, 2014, 2015, 2018, 2019, 2022, 2023, 2024, 2025, 2026, 2045, 2046, 2047, 2049];

    public static async Task<IReadOnlyList<MapDocument>> ReadAsync(string path, bool doomGame, CancellationToken token = default) =>
        (await ReadWithDiagnosticsAsync(path, doomGame, token)).Maps;

    public static Task<MapBrowserResult> ReadWithDiagnosticsAsync(string path, bool doomGame, CancellationToken token = default) =>
        Task.Run(() => new ArchiveScan(doomGame, token).ReadAsync(path), token);

    private sealed class ArchiveScan(bool doomGame, CancellationToken token)
    {
        private readonly List<MapDocument> _maps = [];
        private readonly List<string> _warnings = [];
        private long _expandedBytes;

        public async Task<MapBrowserResult> ReadAsync(string path)
        {
            var fileName = Path.GetFileName(path);
            await using var file = File.OpenRead(path);
            if (Path.GetExtension(fileName).Equals(".wad", StringComparison.OrdinalIgnoreCase) && !HasZipHeader(file))
            {
                var titles = new MapTitles();
                ReadWad(new(file, 0, file.Length), fileName, titles);
                ApplyTitles(titles, 0);
            }
            else
            {
                await VisitArchiveAsync(file, fileName, 0);
            }
            if (_maps.Count == 0 && _warnings.Count > 0)
                throw new InvalidDataException(_warnings[0]);
            return new(_maps.OrderBy(map => MapNameExtractor.MapSortKey(map.Name), StringComparer.OrdinalIgnoreCase).ToArray(),
                _warnings.ToArray());
        }

        private void ReadWad(WadSource wad, string label, MapTitles titles, string? slot = null)
        {
            var directory = wad.ReadDirectory();
            foreach (var lump in directory.Where(lump => MapTitles.IsMetadata(lump.Name)))
            {
                token.ThrowIfCancellationRequested();
                if (lump.Length is > 0 and <= MapTitles.MaximumBytes && wad.Contains(lump))
                    titles.Read(lump.Name, DecodeText(wad.ReadLump(lump)));
            }
            var start = _maps.Count;
            ReadMaps(wad, directory, label, doomGame, token, _maps, _warnings);
            if (slot is not null && _maps.Count == start + 1)
                _maps[start] = _maps[start] with { Name = slot, Title = slot };
        }

        private async Task VisitArchiveAsync(Stream stream, string label, int depth)
        {
            if (depth > 4)
                throw new InvalidDataException("Archive nesting exceeds the map-browser limit.");
            using var archive = ArchiveFactory.OpenArchive(stream);
            var entries = archive.Entries.Where(item => !item.IsDirectory && !IsSidecar(item.Key)).ToArray();
            var titles = new MapTitles();
            var metadataFiles = entries.Where(item => !string.IsNullOrEmpty(item.Key))
                .GroupBy(item => NormalizePath(item.Key!), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);
            var readMetadata = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var archiveStem = Path.GetFileNameWithoutExtension(label).Trim();
            var wadStems = entries.Where(item => string.Equals(Path.GetExtension(item.Key), ".wad", StringComparison.OrdinalIgnoreCase))
                .Select(item => Path.GetFileNameWithoutExtension(item.Key)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in entries)
            {
                var name = NormalizePath(item.Key ?? "");
                var fileName = Path.GetFileName(name);
                var stem = Path.GetFileNameWithoutExtension(fileName);
                var isReadme = Path.GetExtension(fileName).Equals(".txt", StringComparison.OrdinalIgnoreCase) &&
                    (stem.StartsWith("readme", StringComparison.OrdinalIgnoreCase) ||
                        stem.Equals(archiveStem, StringComparison.OrdinalIgnoreCase) || wadStems.Contains(stem));
                if (MapTitles.IsMetadata(fileName) || isReadme)
                    await ReadArchiveMetadataAsync(name);
            }

            var start = _maps.Count;
            foreach (var item in entries)
            {
                token.ThrowIfCancellationRequested();
                var name = NormalizePath(item.Key ?? "");
                var extension = Path.GetExtension(name).ToLowerInvariant();
                if (extension is not (".wad" or ".pk3" or ".pk7" or ".ipk3" or ".ipk7" or ".pke" or ".kpf" or ".zip" or ".7z" or ".rar"))
                    continue;
                var entryLabel = label + " / " + name;
                try
                {
                    await using var payload = await OpenPayloadAsync(item, entryLabel);
                    if (extension == ".wad" && !HasZipHeader(payload))
                    {
                        ReadWad(new(payload, 0, payload.Length), entryLabel, titles, PackagedSlot(name));
                    }
                    else
                    {
                        await VisitArchiveAsync(payload, entryLabel, depth + 1);
                    }
                }
                catch (Exception error) when (error is InvalidDataException or IOException or ArchiveOperationException or NotSupportedException)
                {
                    _warnings.Add($"{entryLabel}: {error.Message}");
                }
            }
            ApplyTitles(titles, start);

            async Task ReadArchiveMetadataAsync(string name, bool included = false)
            {
                token.ThrowIfCancellationRequested();
                if (!metadataFiles.TryGetValue(name, out var item) || item.Size is <= 0 or > MapTitles.MaximumBytes || !readMetadata.Add(name))
                    return;
                try
                {
                    var bytes = new byte[checked((int)item.Size)];
                    using (var source = item.OpenEntryStream())
                        await source.ReadExactlyAsync(bytes, token);
                    foreach (var include in titles.Read(Path.GetFileName(name), DecodeText(bytes), included))
                    {
                        var directory = name.LastIndexOf('/');
                        var relative = directory < 0 ? include : name[..(directory + 1)] + include;
                        await ReadArchiveMetadataAsync(metadataFiles.ContainsKey(include) ? include : relative, included: true);
                    }
                }
                catch (Exception error) when (error is InvalidDataException or IOException or ArchiveOperationException or NotSupportedException)
                {
                    System.Diagnostics.Trace.TraceWarning("Map metadata {0}: {1}", name, error.Message);
                }
            }
        }

        private async Task<Stream> OpenPayloadAsync(IArchiveEntry entry, string label)
        {
            var size = entry.Size;
            if (size < 0 || size > MaximumEntryBytes || size > MaximumExpandedBytes - _expandedBytes)
                throw new InvalidDataException("Embedded map archive exceeds the extraction limit.");
            _expandedBytes += size;
            Stream payload = size <= MemoryEntryBytes
                ? new MemoryStream(checked((int)size))
                : new FileStream(Path.Combine(Path.GetTempPath(), $"DoomLauncher-maps-{Guid.NewGuid():N}.tmp"),
                    FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 128 * 1024,
                    FileOptions.Asynchronous | FileOptions.RandomAccess | FileOptions.DeleteOnClose);
            try
            {
                using var source = entry.OpenEntryStream();
                var buffer = new byte[128 * 1024];
                for (long remaining = size; remaining > 0;)
                {
                    var wanted = (int)Math.Min(buffer.Length, remaining);
                    var read = await source.ReadAsync(buffer.AsMemory(0, wanted), token);
                    if (read == 0)
                        break;
                    await payload.WriteAsync(buffer.AsMemory(0, read), token);
                    remaining -= read;
                }
                if (source.ReadByte() != -1)
                    throw new InvalidDataException("Archive entry exceeds its declared size.");
                if (payload.Length != size)
                    _warnings.Add($"{label}: Archive entry is shorter than its declared size.");
                payload.Position = 0;
                return payload;
            }
            catch
            {
                await payload.DisposeAsync();
                throw;
            }
        }

        private void ApplyTitles(MapTitles titles, int start)
        {
            for (var index = start; index < _maps.Count; index++)
            {
                var map = _maps[index];
                if (map.Title == map.Name && titles.Resolve(map.Name) is { } title)
                    _maps[index] = map with { Title = title };
            }
        }

        private static bool IsSidecar(string? path) => NormalizePath(path ?? "").Split('/')
            .Any(part => part.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) || part.StartsWith("._", StringComparison.Ordinal));

        private static string? PackagedSlot(string path)
        {
            var directory = Path.GetDirectoryName(path);
            var slot = Path.GetFileNameWithoutExtension(path);
            return string.Equals(Path.GetFileName(directory), "maps", StringComparison.OrdinalIgnoreCase) && IsMapName(slot)
                ? slot.ToUpperInvariant()
                : null;
        }
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/').TrimStart('/');

    private static bool HasZipHeader(Stream stream)
    {
        Span<byte> signature = stackalloc byte[4];
        if (stream.Length < signature.Length)
            return false;
        stream.Position = 0;
        stream.ReadExactly(signature);
        stream.Position = 0;
        return signature.SequenceEqual("PK\x03\x04"u8) || signature.SequenceEqual("PK\x05\x06"u8);
    }

    private static bool IsMapName(string name) => name.Length is > 0 and <= 64 &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');

    private static string DecodeText(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes);
        return text.Contains('\ufffd') ? Encoding.Latin1.GetString(bytes) : text.TrimStart('\ufeff');
    }

    private sealed record Lump(string Name, int Offset, int Length);

    private sealed record WadSource(Stream Stream, long Offset, long Length)
    {
        public bool Contains(Lump lump) => lump.Length >= 0 && (lump.Length == 0 ||
            (lump.Offset >= 0 && lump.Offset + (long)lump.Length <= Length));

        private void ReadAt(int offset, Span<byte> destination)
        {
            if (offset < 0 || offset + (long)destination.Length > Length)
                throw new InvalidDataException("WAD lump exceeds file bounds.");
            Stream.Position = Offset + offset;
            Stream.ReadExactly(destination);
        }

        public IReadOnlyList<Lump> ReadDirectory()
        {
            Span<byte> header = stackalloc byte[12];
            if (Length < header.Length)
                throw new InvalidDataException("Invalid WAD header.");
            ReadAt(0, header);
            if (!(header[..4].SequenceEqual("IWAD"u8) || header[..4].SequenceEqual("PWAD"u8)))
                throw new InvalidDataException("Invalid WAD header.");
            var count = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
            var offset = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
            if (count is < 0 or > 100000 || offset < 0 || offset + count * 16L > Length)
                throw new InvalidDataException("Invalid WAD directory.");
            var directory = new byte[count * 16];
            ReadAt(offset, directory);
            var lumps = new List<Lump>(count);
            for (var index = 0; index < directory.Length; index += 16)
            {
                var entry = directory.AsSpan(index, 16);
                var name = entry[8..];
                var terminator = name.IndexOf((byte)0);
                if (terminator >= 0)
                    name = name[..terminator];
                lumps.Add(new(Encoding.ASCII.GetString(name).ToUpperInvariant(),
                    BinaryPrimitives.ReadInt32LittleEndian(entry), BinaryPrimitives.ReadInt32LittleEndian(entry[4..])));
            }
            return lumps;
        }

        public byte[] ReadLump(Lump lump)
        {
            if (!Contains(lump) || lump.Length > MaximumLumpBytes)
                throw new InvalidDataException($"Invalid size or offset for {lump.Name}.");
            if (lump.Length == 0)
                return [];
            var bytes = new byte[lump.Length];
            ReadAt(lump.Offset, bytes);
            return bytes;
        }

        public WadSource? OpenEmbeddedMap(Lump lump)
        {
            if (lump.Length < 12 || !Contains(lump))
                return null;
            Span<byte> magic = stackalloc byte[4];
            ReadAt(lump.Offset, magic);
            return magic.SequenceEqual("PWAD"u8) || magic.SequenceEqual("IWAD"u8)
                ? new(Stream, Offset + lump.Offset, lump.Length)
                : null;
        }
    }

    public static IReadOnlyList<MapDocument> ReadWad(byte[] bytes, string entry, bool doomGame, CancellationToken token = default)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var wad = new WadSource(stream, 0, stream.Length);
        var maps = new List<MapDocument>();
        var warnings = new List<string>();
        ReadMaps(wad, wad.ReadDirectory(), entry, doomGame, token, maps, warnings);
        if (warnings.Count > 0)
            throw new InvalidDataException(warnings[0]);
        return maps;
    }

    internal static Dictionary<string, byte[]> ReadGraphicLumps(Stream stream, IReadOnlySet<string> targets)
    {
        var wad = new WadSource(stream, 0, stream.Length);
        return wad.ReadDirectory()
            .Where(lump => lump.Length is > 0 and <= 4 * 1024 * 1024 && targets.Contains(lump.Name) && wad.Contains(lump))
            .GroupBy(lump => lump.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => wad.ReadLump(group.Last()), StringComparer.OrdinalIgnoreCase);
    }

    private static void ReadMaps(WadSource wad, IReadOnlyList<Lump> lumps, string entry, bool doomGame,
        CancellationToken token, List<MapDocument> result, List<string> warnings, bool allowEmbedded = true)
    {
        for (var start = 0; start < lumps.Count; start++)
        {
            token.ThrowIfCancellationRequested();
            var marker = lumps[start];
            try
            {
                if (start + 1 < lumps.Count && lumps[start + 1].Name is "THINGS" or "TEXTMAP" && IsMapName(marker.Name))
                {
                    if (lumps[start + 1].Name == "TEXTMAP")
                    {
                        result.Add(ReadUdmf(DecodeText(wad.ReadLump(lumps[start + 1])), marker.Name, entry, doomGame, token));
                        continue;
                    }
                    var parts = new Dictionary<string, Lump>();
                    for (var index = start + 1; index < lumps.Count && IsBinaryMapLump(lumps[index].Name); index++)
                    {
                        if (!parts.TryAdd(lumps[index].Name, lumps[index]))
                            break;
                    }
                    // Standalone THINGS patches can appear alongside the actual maps.
                    if (parts.ContainsKey("VERTEXES") && parts.ContainsKey("LINEDEFS"))
                        result.Add(ReadBinaryMap(wad, parts, marker.Name, entry, doomGame));
                }
                else if (allowEmbedded && MapTitles.IsNumberedSlot(marker.Name) && wad.OpenEmbeddedMap(marker) is { } nested)
                {
                    var first = result.Count;
                    ReadMaps(nested, nested.ReadDirectory(), entry, doomGame, token, result, warnings, allowEmbedded: false);
                    if (result.Count == first + 1)
                        result[first] = result[first] with { Name = marker.Name, Title = marker.Name };
                }
            }
            catch (InvalidDataException error)
            {
                warnings.Add($"{entry} / {marker.Name}: {error.Message}");
            }
        }
    }

    private static bool IsBinaryMapLump(string name) => name is "THINGS" or "LINEDEFS" or "SIDEDEFS" or "VERTEXES"
        or "SEGS" or "SSECTORS" or "NODES" or "SECTORS" or "REJECT" or "BLOCKMAP" or "BEHAVIOR" or "SCRIPTS"
        or "LEAFS" or "LIGHTS" or "MACROS" or "DIALOGUE" or "ZNODES";

    private static MapDocument ReadBinaryMap(WadSource wad, Dictionary<string, Lump> parts, string name, string entry, bool doomGame)
    {
        var doom64 = parts.ContainsKey("LEAFS") && parts.ContainsKey("LIGHTS");
        var hexen = !doom64 && parts.ContainsKey("BEHAVIOR");
        var vertexData = Records("VERTEXES", doom64 ? 8 : 4, out var vertexSize);
        var vertices = new MapVertex[vertexData.Length / vertexSize];
        for (var index = 0; index < vertices.Length; index++)
        {
            var vertex = vertexData.AsSpan(index * vertexSize, vertexSize);
            vertices[index] = doom64
                ? new(BinaryPrimitives.ReadInt32LittleEndian(vertex) / 65536.0, BinaryPrimitives.ReadInt32LittleEndian(vertex[4..]) / 65536.0)
                : new(BinaryPrimitives.ReadInt16LittleEndian(vertex), BinaryPrimitives.ReadInt16LittleEndian(vertex[2..]));
        }

        var lineData = Records("LINEDEFS", hexen || doom64 ? 16 : 14, out var lineSize);
        var lines = new MapLine[lineData.Length / lineSize];
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lineData.AsSpan(index * lineSize, lineSize);
            var a = BinaryPrimitives.ReadUInt16LittleEndian(line);
            var b = BinaryPrimitives.ReadUInt16LittleEndian(line[2..]);
            if (a >= vertices.Length || b >= vertices.Length)
                throw new InvalidDataException("Linedef references an invalid vertex.");
            lines[index] = new(a, b, (BinaryPrimitives.ReadUInt16LittleEndian(line[4..]) & 4) != 0);
        }

        var thingData = Records("THINGS", doom64 ? 14 : hexen ? 20 : 10, out var thingSize);
        var things = thingData.Length / thingSize;
        int? monsters = null;
        int? items = null;
        if (doomGame && !doom64)
        {
            monsters = 0;
            items = 0;
            for (var index = hexen ? 10 : 6; index < thingData.Length; index += thingSize)
            {
                var type = BinaryPrimitives.ReadUInt16LittleEndian(thingData.AsSpan(index));
                if (DoomMonsters.Contains(type)) monsters++;
                if (DoomItems.Contains(type)) items++;
            }
        }

        var sectorData = Records("SECTORS", doom64 ? 24 : 26, out var sectorSize);
        int? secrets = null;
        if (!hexen)
        {
            secrets = 0;
            for (var index = 22; index < sectorData.Length; index += sectorSize)
            {
                var value = BinaryPrimitives.ReadUInt16LittleEndian(sectorData.AsSpan(index));
                if (doom64 ? (value & 32) != 0 : value == 9 || (value & 128) != 0)
                    secrets++;
            }
        }
        return new(name, name, entry, doom64 ? "Doom 64" : hexen ? "Hexen" : "Doom", vertices, lines,
            things, sectorData.Length / sectorSize, monsters, items, secrets);

        byte[] Records(string kind, int size, out int stride)
        {
            stride = size;
            if (!parts.TryGetValue(kind, out var lump))
                return [];
            if (lump.Length % size != 0)
                throw new InvalidDataException($"Incomplete WAD {kind} record.");
            return wad.ReadLump(lump);
        }
    }

    internal static Color PreviewBackground => Color.FromArgb(22, 24, 26);

    public static Task<byte[]> RenderPreviewAsync(MapDocument map, CancellationToken token = default) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        using var image = new Bitmap(1400, 1000); using var graphics = Graphics.FromImage(image); graphics.Clear(PreviewBackground);
        if (map.Vertices.Count > 0)
        {
            var minX = map.Vertices.Min(p => p.X); var maxX = map.Vertices.Max(p => p.X); var minY = map.Vertices.Min(p => p.Y); var maxY = map.Vertices.Max(p => p.Y);
            var scale = Math.Min(1340 / Math.Max(1, maxX - minX), 940 / Math.Max(1, maxY - minY));
            using var wall = new Pen(Color.FromArgb(235, 235, 235), 1); using var twoSided = new Pen(Color.FromArgb(55, 135, 135), 1);
            foreach (var line in map.Lines)
            {
                token.ThrowIfCancellationRequested(); var a = map.Vertices[line.Start]; var b = map.Vertices[line.End];
                graphics.DrawLine(line.TwoSided ? twoSided : wall, (float)(30 + (a.X - minX) * scale), (float)(970 - (a.Y - minY) * scale),
                    (float)(30 + (b.X - minX) * scale), (float)(970 - (b.Y - minY) * scale));
            }
        }
        using var output = new MemoryStream();
        image.Save(output, ImageFormat.Png);
        return output.ToArray();
    }, token);
}
