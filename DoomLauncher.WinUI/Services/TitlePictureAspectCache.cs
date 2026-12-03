using System.Collections.Concurrent;
using System.Text.Json;

namespace DoomLauncher.WinUI.Services;

internal sealed class TitlePictureAspectCache
{
    private readonly record struct Entry(long Length, long Modified, long Created, bool CorrectAspect)
    {
        internal bool Matches(FileInfo file) => Length == file.Length
            && Modified == file.LastWriteTimeUtc.Ticks && Created == file.CreationTimeUtc.Ticks;
    }

    private readonly string _path;
    private readonly Dictionary<string, Entry> _previous;
    private readonly ConcurrentDictionary<string, Entry> _current = new(StringComparer.Ordinal);

    internal TitlePictureAspectCache(string databaseDirectory)
    {
        _path = Path.Combine(databaseDirectory, "Data", "UserState", "titlepic-aspects-v1.json");
        try
        {
            using var stream = File.OpenRead(_path);
            _previous = JsonSerializer.Deserialize<Dictionary<string, Entry>>(stream) ?? [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            _previous = [];
        }
    }

    internal bool UsesDoomPixelAspect(FileInfo file)
    {
        // Only files enumerated directly inside TitlePics reach this cache.
        // Their names stay valid when the portable installation moves.
        if (!_previous.TryGetValue(file.Name, out var saved) || !saved.Matches(file))
        {
            var correct = SqliteLibraryCatalog.ReadTitlePictureAspect(file.FullName);
            if (!correct.HasValue) return false;
            saved = new Entry(file.Length, file.LastWriteTimeUtc.Ticks, file.CreationTimeUtc.Ticks, correct.Value);
        }
        _current[file.Name] = saved;
        return saved.CorrectAspect;
    }

    internal void Save()
    {
        if (_current.Count == _previous.Count && _current.All(pair =>
            _previous.TryGetValue(pair.Key, out var saved) && saved == pair.Value))
            return;

        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var stream = File.Create(temporary)) JsonSerializer.Serialize(stream, _current);
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Read-only settings and concurrent refreshes must still return a usable catalog.
            try { File.Delete(temporary); }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException) { }
        }
    }
}
