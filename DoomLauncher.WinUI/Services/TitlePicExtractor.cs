using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.RegularExpressions;
using SharpCompress.Archives;

namespace DoomLauncher.WinUI.Services;

internal static class TitlePicExtractor
{
    private static readonly string[] TitleNames = ["TITLEPIC", "TITLE"];
    private static readonly string[] WadTitleNames = [.. TitleNames, "DMENUPIC"];
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp"];
    private static readonly string[] PackageExtensions = [".pk3", ".pk7", ".ipk3", ".ipk7"];
    private static readonly string[] MenuLogoNames = ["M_DOOM", "M_HTIC", "M_HEXEN", "M_STRIFE", "M_CHEX"];
    private static readonly string[] Definitions = ["ZMAPINFO", "MAPINFO", "DDFGAME"];
    private static readonly Regex DefinitionTokens = new(
        """//[^\r\n]*|/\*[\s\S]*?(?:\*/|\z)|"(?:\\.|[^"\\])*"|[a-zA-Z0-9_./-]+|[^\s]""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static string? ReadTitleReference(byte[] data, string definition)
    {
        var tokens = DefinitionTokens.Matches(Encoding.UTF8.GetString(data))
            .Select(m => m.Value).Where(t => !t.StartsWith("//") && !t.StartsWith("/*")).ToArray();
        var ddf = definition == "DDFGAME";
        var depth = 0;
        var gameInfo = false;
        string? reference = null;
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token == "{")
            {
                if (depth++ == 0)
                    gameInfo = i > 0 && tokens[i - 1].Equals("gameinfo", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (token == "}")
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }
            if ((ddf ? depth != 0 : depth != 1 || !gameInfo)
                || !token.Equals(ddf ? "TITLE_GRAPHIC" : "titlepage", StringComparison.OrdinalIgnoreCase)
                || i + 2 >= tokens.Length || tokens[i + 1] != "=")
                continue;
            var value = tokens[i + 2].Trim('"');
            if (value.Length == 0 || !value.All(c => char.IsAsciiLetterOrDigit(c) || "_-./".Contains(c)))
                continue;
            if (ddf) return value; // EDGE can cycle multiple title graphics.
            reference = value;
        }
        return reference;
    }

    private static bool IsDefinition(string? key, string definition)
    {
        var path = key?.Replace('\\', '/');
        return string.Equals(path, definition, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, definition + ".txt", StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, definition + ".lmp", StringComparison.OrdinalIgnoreCase)
            || (definition == "DDFGAME" && (string.Equals(path, "games.ddf", StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, "ddf/games.ddf", StringComparison.OrdinalIgnoreCase)));
    }

    public static async Task<byte[]?> TryExtractPngAsync(
        string archivePath,
        CancellationToken cancellationToken)
        => await TryExtractPngAsync(
            archivePath,
            internalWadFileName: null,
            cancellationToken);

    public static Task<byte[]?> TryExtractPngAsync(
        string archivePath,
        string? internalWadFileName,
        CancellationToken cancellationToken) =>
        Task.Run(() => TryExtractCoreAsync(archivePath, internalWadFileName, cancellationToken), cancellationToken);

    internal static async Task<byte[]?> TryExtractMenuLogoAsync(string archivePath, string? internalFile, CancellationToken token)
    {
        var selectedFile = string.IsNullOrWhiteSpace(internalFile) ? null : Path.GetFileName(internalFile);
        using var payload = await ArchivePayload.OpenAsync(archivePath, token, selectedFile);
        var extension = Path.GetExtension(payload.Path);
        if (extension.Equals(".wad", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = File.OpenRead(payload.Path);
            var targets = new HashSet<string>(MenuLogoNames, StringComparer.OrdinalIgnoreCase) { "PLAYPAL" };
            var lumps = MapBrowserService.ReadGraphicLumps(stream, targets);
            foreach (var name in MenuLogoNames)
                if (lumps.TryGetValue(name, out var graphic)
                    && DecodeTitle(graphic, null, lumps.GetValueOrDefault("PLAYPAL")) is { } logo)
                    return logo;
        }
        else if (PackageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            using var archive = ArchiveFactory.OpenArchive(payload.Path);
            var entries = archive.Entries.Where(entry => !entry.IsDirectory && entry.Size is > 0 and <= 4 * 1024 * 1024).ToArray();
            var paletteEntry = entries.LastOrDefault(entry => IsDefinition(entry.Key, "PLAYPAL"));
            foreach (var name in MenuLogoNames)
            {
                var graphic = entries.LastOrDefault(entry => TitleNamesEqual(entry.Key ?? "", name));
                if (graphic is null) continue;
                var bytes = await ReadEntryAsync(graphic, token);
                var palette = paletteEntry is null ? null : await ReadEntryAsync(paletteEntry, token);
                if (DecodeTitle(bytes, null, palette) is { } logo) return logo;
            }
        }
        return null;
    }

    private static async Task<byte[]?> TryExtractCoreAsync(
        string archivePath, string? internalWadFileName, CancellationToken cancellationToken)
    {
        archivePath = Path.GetFullPath(archivePath);
        if (!File.Exists(archivePath))
            return null;

        var selectedPackage = PackageExtensions.Contains(Path.GetExtension(internalWadFileName), StringComparer.OrdinalIgnoreCase)
            ? Path.GetFileName(internalWadFileName) : null;
        using var payload = await ArchivePayload.OpenAsync(archivePath, cancellationToken, selectedPackage);
        if (selectedPackage is not null && !payload.FileName.Equals(selectedPackage, StringComparison.OrdinalIgnoreCase))
            return null;
        archivePath = payload.Path;

        var extension = Path.GetExtension(archivePath);
        if (extension.Equals(".wad", StringComparison.OrdinalIgnoreCase))
        {
            return TryExtractFromWad(
                await File.ReadAllBytesAsync(archivePath, cancellationToken));
        }
        var isPackage = PackageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
        if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) && !isPackage)
        {
            return null;
        }

        using var archive = ArchiveFactory.OpenArchive(archivePath);
        var entries = archive.Entries
            .Where(entry => !entry.IsDirectory)
            .ToArray();
        var usePackageImages = string.IsNullOrWhiteSpace(internalWadFileName)
            || (isPackage
                && payload.FileName.Equals(Path.GetFileName(internalWadFileName), StringComparison.OrdinalIgnoreCase));
        if (usePackageImages)
        {
            foreach (var definition in Definitions)
            {
                var config = entries.LastOrDefault(e => IsDefinition(e.Key, definition));
                if (config is null || config.Size > 4 * 1024 * 1024) continue;
                var name = ReadTitleReference(await ReadEntryAsync(config, cancellationToken), definition);
                if (name is null) continue;
                var graphic = entries.LastOrDefault(e =>
                {
                    var key = (e.Key ?? "").Replace('\\', '/');
                    var folder = Path.GetDirectoryName(key)?.Replace('\\', '/');
                    var extension = Path.GetExtension(key);
                    return key.Equals(name, StringComparison.OrdinalIgnoreCase)
                        || ((string.IsNullOrEmpty(folder) || folder.Equals("graphics", StringComparison.OrdinalIgnoreCase)
                            || folder.Equals("textures", StringComparison.OrdinalIgnoreCase))
                            && (extension.Length == 0 || extension.Equals(".lmp", StringComparison.OrdinalIgnoreCase)
                                || ImageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                            && TitleNamesEqual(key, name));
                });
                if (graphic is null) continue;
                var palette = entries.LastOrDefault(e => IsDefinition(e.Key, "PLAYPAL"));
                var png = DecodeTitle(await ReadEntryAsync(graphic, cancellationToken), null,
                    palette is null ? null : await ReadEntryAsync(palette, cancellationToken));
                if (png is not null) return png;
            }
        }
        foreach (var titleName in usePackageImages ? TitleNames : Array.Empty<string>())
        {
            var imageEntry = entries.FirstOrDefault(entry =>
                TitleNamesEqual(entry.Key ?? string.Empty, titleName)
                && ImageExtensions.Contains(
                    Path.GetExtension(entry.Key),
                    StringComparer.OrdinalIgnoreCase));
            if (imageEntry is null)
                continue;
            var data = await ReadEntryAsync(imageEntry, cancellationToken);
            var png = ConvertStandardImageToPng(data);
            if (png is not null)
                return png;
        }

        var wadEntries = entries.Where(entry =>
                Path.GetExtension(entry.Key ?? string.Empty)
                    .Equals(".wad", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (!string.IsNullOrWhiteSpace(internalWadFileName))
        {
            wadEntries = wadEntries
                .Where(entry => Path.GetFileName(entry.Key ?? string.Empty).Equals(
                    Path.GetFileName(internalWadFileName),
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();
        }
        foreach (var wadEntry in wadEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var png = TryExtractFromWad(
                await ReadEntryAsync(wadEntry, cancellationToken));
            if (png is not null)
                return png;
        }
        if (!isPackage && internalWadFileName is null && wadEntries.Length == 0)
        {
            var packages = entries.Where(e => PackageExtensions.Contains(Path.GetExtension(e.Key),
                StringComparer.OrdinalIgnoreCase)).Take(2).ToArray();
            if (packages.Length == 1 && packages[0].Key is { } key)
                return await TryExtractCoreAsync(archivePath, Path.GetFileName(key), cancellationToken);
        }
        return null;
    }

    private static async Task<byte[]> ReadEntryAsync(
        IArchiveEntry entry,
        CancellationToken cancellationToken)
    {
        await using var source = entry.OpenEntryStream();
        await using var destination = new MemoryStream(
            entry.Size > 0 && entry.Size <= int.MaxValue
                ? checked((int)entry.Size)
                : 0);
        await source.CopyToAsync(destination, cancellationToken);
        return destination.ToArray();
    }

    private static bool TitleNamesEqual(string path, string expected) =>
        Path.GetFileNameWithoutExtension(path)
            .Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static byte[]? TryExtractFromWad(byte[] wad)
    {
        if (!TryReadWadLumps(wad, out var lumps))
            return null;
        byte[]? Find(string name) => lumps.LastOrDefault(lump =>
            lump.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Data;
        var configuredNames = Definitions.Select(name => Find(name) is { Length: <= 4194304 } data
            ? ReadTitleReference(data, name) : null).OfType<string>();
        foreach (var name in configuredNames.Concat(WadTitleNames).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Find(name) is not { Length: > 0 } graphic) continue;
            var png = DecodeTitle(graphic, Find("TITLEPAL"), Find("PLAYPAL"));
            if (png is not null) return png;
        }
        return null;
    }

    private static byte[]? DecodeTitle(byte[] data, byte[]? titlePalette, byte[]? paletteData)
    {
        var direct = ConvertStandardImageToPng(data);
        if (direct is not null)
            return direct;

        if (titlePalette is { Length: >= 768 })
        {
            using var alphaTitle = DecodeEarlyAlphaTitle(data, titlePalette);
            if (alphaTitle is not null)
                return SavePng(alphaTitle);
        }

        if (paletteData is null)
        {
            var defaultPalette = Path.Combine(
                AppContext.BaseDirectory,
                "Assets",
                "DoomPLAYPAL.LMP");
            if (File.Exists(defaultPalette))
                paletteData = File.ReadAllBytes(defaultPalette);
        }
        if (paletteData is null || paletteData.Length < 256 * 3)
            return null;
        using var bitmap = DecodePaletteImage(data, paletteData);
        if (bitmap is null)
            return null;
        return SavePng(bitmap);
    }

    private static byte[]? ConvertStandardImageToPng(byte[] data)
    {
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var image = Image.FromStream(stream, useEmbeddedColorManagement: true);
            using var bitmap = new Bitmap(image);
            return SavePng(bitmap);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static byte[] SavePng(Image image)
    {
        using var output = new MemoryStream();
        image.Save(output, ImageFormat.Png);
        return output.ToArray();
    }

    private static Bitmap? DecodePaletteImage(byte[] data, byte[] palette)
    {
        var flatDimensions = data.Length switch
        {
            320 * 200 => (Width: 320, Height: 200),
            560 * 200 => (Width: 560, Height: 200),
            256 * 256 => (Width: 256, Height: 256),
            128 * 128 => (Width: 128, Height: 128),
            64 * 64 => (Width: 64, Height: 64),
            _ => (Width: 0, Height: 0),
        };
        if (flatDimensions.Width > 0)
        {
            var flat = new Bitmap(
                flatDimensions.Width,
                flatDimensions.Height,
                PixelFormat.Format32bppArgb);
            for (var y = 0; y < flat.Height; y++)
            {
                for (var x = 0; x < flat.Width; x++)
                {
                    flat.SetPixel(
                        x,
                        y,
                        PaletteColor(palette, data[(y * flat.Width) + x]));
                }
            }
            return flat;
        }

        if (data.Length < 12)
            return null;
        var width = BitConverter.ToInt16(data, 0);
        var height = BitConverter.ToInt16(data, 2);
        if (width <= 0
            || height <= 0
            || width > 4096
            || height > 4096
            || 8L + (width * 4L) > data.Length)
        {
            return null;
        }
        var patch = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        for (var column = 0; column < width; column++)
        {
            var cursor = BitConverter.ToInt32(data, 8 + (column * 4));
            if (cursor < 0 || cursor >= data.Length)
                continue;
            var previousRow = -1;
            while (cursor < data.Length)
            {
                var rowStart = (int)data[cursor++];
                if (rowStart == 0xFF)
                    break;
                if (cursor + 2 > data.Length)
                    break;
                var count = data[cursor++];
                cursor++;
                if (rowStart <= previousRow)
                    rowStart += previousRow;
                previousRow = rowStart;
                for (var pixel = 0; pixel < count && cursor < data.Length; pixel++)
                {
                    var y = rowStart + pixel;
                    var paletteIndex = data[cursor++];
                    if (y >= 0 && y < height)
                        patch.SetPixel(column, y, PaletteColor(palette, paletteIndex));
                }
                if (cursor < data.Length)
                    cursor++;
            }
        }
        return patch;
    }

    private static Color PaletteColor(byte[] palette, byte index)
    {
        var offset = index * 3;
        return Color.FromArgb(
            255,
            palette[offset],
            palette[offset + 1],
            palette[offset + 2]);
    }

    private static Bitmap? DecodeEarlyAlphaTitle(byte[] data, byte[] palette)
    {
        const int width = 320;
        const int height = 200;
        const int planeWidth = width / 4;
        var linear = data.Length == width * height + 8 && BitConverter.ToUInt16(data, 0) == width;
        var planar = data.Length == width * height + 4 && BitConverter.ToUInt16(data, 0) == planeWidth;
        if ((!linear && !planar) || BitConverter.ToUInt16(data, 2) != height)
            return null;

        // The 0.2 header precedes a linear image. The 0.3 header precedes four
        // VGA planes, each holding every fourth pixel of each scan line.
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var index = linear ? 8 + y * width + x : 4 + (x % 4) * planeWidth * height + y * planeWidth + x / 4;
            bitmap.SetPixel(x, y, PaletteColor(palette, data[index]));
        }
        return bitmap;
    }

    private static bool TryReadWadLumps(
        byte[] wad,
        out IReadOnlyList<WadLump> lumps)
    {
        lumps = [];
        if (wad.Length < 12)
            return false;
        var magic = System.Text.Encoding.ASCII.GetString(wad, 0, 4);
        if (magic is not ("IWAD" or "PWAD"))
            return false;
        var count = BitConverter.ToInt32(wad, 4);
        var directoryOffset = BitConverter.ToInt32(wad, 8);
        if (count < 0
            || directoryOffset < 0
            || (long)directoryOffset + ((long)count * 16) > wad.Length)
        {
            return false;
        }

        var result = new List<WadLump>(count);
        for (var index = 0; index < count; index++)
        {
            var offset = directoryOffset + (index * 16);
            var dataOffset = BitConverter.ToInt32(wad, offset);
            var dataLength = BitConverter.ToInt32(wad, offset + 4);
            if (dataOffset < 0
                || dataLength < 0
                || (long)dataOffset + dataLength > wad.Length)
            {
                continue;
            }
            var name = System.Text.Encoding.ASCII
                .GetString(wad, offset + 8, 8)
                .TrimEnd('\0');
            result.Add(new WadLump(
                name,
                wad.AsSpan(dataOffset, dataLength).ToArray()));
        }
        lumps = result;
        return true;
    }

    private readonly record struct WadLump(string Name, byte[]? Data);
}
