using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DoomLauncher.WinUI.Services;

public sealed class SqliteLaunchOptionsCatalog(
    IDoomLauncherDatabaseLocator databaseLocator,
    UiLocalization localization) : ILaunchOptionsCatalog
{
    public async Task<LaunchOptionsResult> LoadAsync(
        int gameFileId,
        CancellationToken cancellationToken = default)
    {
        var databasePath = databaseLocator.FindDatabase();
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = true,
        }.ToString();

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var maps = await LoadMapsAsync(connection, gameFileId, cancellationToken);
        var sourcePorts = (await SqliteNativeLibraryService.LoadSourcePortChoicesAsync(
            connection, includeArchived: false, cancellationToken))
            .Select(choice => new LaunchOptionChoice(choice.Id, choice.Name)).ToList();
        var iwads = (await SqliteNativeLibraryService.LoadIwadChoicesAsync(connection, cancellationToken))
            .Select(choice => new LaunchOptionChoice(choice.Id, choice.Name)).ToList();

        sourcePorts.Insert(0, new LaunchOptionChoice(null, localization.Get("Automatic")));
        iwads.Insert(0, new LaunchOptionChoice(null, localization.Get("Automatic")));
        maps.Insert(0, new LaunchValueChoice(null, localization.Get("Automatic")));
        var skills = new List<LaunchValueChoice>
        {
            new(null, localization.Get("Automatic")),
            new("1", localization.Get("SkillOne")),
            new("2", localization.Get("SkillTwo")),
            new("3", localization.Get("SkillThree")),
            new("4", localization.Get("SkillFour")),
            new("5", localization.Get("SkillFive")),
        };
        return new LaunchOptionsResult(sourcePorts, iwads, maps, skills);
    }

    private static async Task<List<LaunchValueChoice>> LoadMapsAsync(
        SqliteConnection connection,
        int gameFileId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT Map FROM GameFiles WHERE GameFileID = $gameFileId;";
        command.Parameters.AddWithValue("$gameFileId", gameFileId);
        // ExecuteScalar distinguishes a missing row from a stored SQL NULL.
        var stored = await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                $"Der Bibliothekseintrag {gameFileId} wurde nicht gefunden.");
        var value = Convert.ToString(stored, CultureInfo.InvariantCulture);
        return MapNameExtractor.ParseStored(value)
            .Select(map => new LaunchValueChoice(map, map))
            .ToList();
    }
}
