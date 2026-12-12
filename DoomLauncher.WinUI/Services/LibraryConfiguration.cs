using Microsoft.Data.Sqlite;

namespace DoomLauncher.WinUI.Services;

internal static class LibraryConfiguration
{
    internal static async Task<Dictionary<string, string>> ReadAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name, Value FROM Configuration;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result[reader.GetString(0)] = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
        return result;
    }

    internal static async Task UpsertAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string name,
        string value,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            UPDATE Configuration
            SET Value = $value
            WHERE Name = $name;
            """;
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$value", value);
        if (await command.ExecuteNonQueryAsync(cancellationToken) > 0)
            return;

        command.CommandText =
            """
            INSERT INTO Configuration
                (Name, Value, AvailableValues, UserCanModify)
            VALUES
                ($name, $value, '', 1);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
