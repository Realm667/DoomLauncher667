using System.Security.Cryptography;

namespace DoomLauncher.WinUI.Services;

public sealed partial class SqliteNativeLibraryService
{
    private const string Alpha02Md5 = "740901119ba2953e3c7f3764eca6e128";
    private const string Alpha03Md5 = "dae9b1eea1a8e090fdfa5707187f4a43";

    public async Task RepairEarlyAlphaArtworkAsync(CancellationToken cancellationToken = default)
    {
        var database = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var configuration = await LibraryConfiguration.ReadAsync(connection, cancellationToken);
        var dataRoot = ResolveGameFileDirectory(database, configuration);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT meta.Md5, game.FileName, iwad.FileName, art.FileName
            FROM WinUI_IwadMetadata meta
            JOIN IWads iwad ON iwad.IWadID = meta.IWadID
            JOIN GameFiles game ON game.GameFileID = iwad.GameFileID
            JOIN Files art ON art.GameFileID = game.GameFileID AND art.FileTypeID = 6
            WHERE meta.Md5 COLLATE NOCASE IN ($alpha02, $alpha03)
              AND NOT EXISTS (
                SELECT 1 FROM Files other WHERE other.FileID <> art.FileID
                AND other.FileTypeID IN (4, 6) AND other.FileName = art.FileName COLLATE NOCASE)
            """;
        command.Parameters.AddWithValue("$alpha02", Alpha02Md5);
        command.Parameters.AddWithValue("$alpha03", Alpha03Md5);
        var candidates = new List<(string Md5, string Archive, string Payload, string Artwork)>();
        await using (var rows = await command.ExecuteReaderAsync(cancellationToken))
            while (await rows.ReadAsync(cancellationToken))
                candidates.Add((rows.GetString(0), rows.GetString(1), rows.GetString(2), rows.GetString(3)));

        foreach (var (md5, archive, payload, artwork) in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (artwork != Path.GetFileName(artwork)
                || !Path.GetExtension(artwork).Equals(".png", StringComparison.OrdinalIgnoreCase)
                || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(artwork), "N", out _))
                continue;
            var target = Path.Combine(dataRoot, "TitlePics", artwork);
            // Only replace the exact corrupt PNG produced by the previous decoder.
            // A custom image, a missing image or a different generated file is left alone.
            var oldHash = md5.Equals(Alpha02Md5, StringComparison.OrdinalIgnoreCase)
                ? "822E1F74FEA1A8BBE01FF0DC82384A391D47FBA5CAA3EB69BE8C61A44742E472"
                : "724F8D197C16F5BB0F5E3C5F153A27DFFCED39D0791B3725328270F99C30013A";
            var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (!await MatchesLegacyAsync(target, oldHash, cancellationToken)) continue;
                var source = Path.GetFullPath(Path.Combine(dataRoot, archive));
                if (!File.Exists(source)) continue;
                var detection = await IwadVersionDetector.DetectAsync(source, payload, cancellationToken);
                if (!detection.Md5.Equals(md5, StringComparison.OrdinalIgnoreCase)) continue;
                var image = await TitlePicExtractor.TryExtractPngAsync(source, payload, cancellationToken);
                if (image is null) continue;
                await File.WriteAllBytesAsync(temporary, image, cancellationToken);
                if (await MatchesLegacyAsync(target, oldHash, cancellationToken))
                    File.Move(temporary, target, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                or SharpCompress.Common.ArchiveException)
            {
                System.Diagnostics.Trace.TraceWarning("Doom Alpha artwork: {0}", error.Message);
            }
            finally { DeleteIfExists(temporary); }
        }
    }

    private static async Task<bool> MatchesLegacyAsync(string path, string expected, CancellationToken token)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length > 256 * 1024 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            return false;
        await using var input = file.OpenRead();
        return Convert.ToHexString(await SHA256.HashDataAsync(input, token)) == expected;
    }
}
