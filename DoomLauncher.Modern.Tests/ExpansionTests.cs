using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DoomLauncher.Modern.Core.Launch;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.Data.Sqlite;

internal static class ExpansionTests
{
    private sealed class Locator(string path) : IDoomLauncherDatabaseLocator { public string FindDatabase() => path; }
    private sealed record Fixture(string Root, SqliteNativeLibraryService Library, LibraryFeatureStore Store, NativeImportResult Mod);
    private static void Check(bool condition, string name)
    { if (!condition) throw new InvalidOperationException(name); Console.WriteLine("PASS " + name); }
    private static async Task Reject(Func<Task> action, string name)
    { try { await action(); } catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or ArgumentException or SqliteException or JsonException) { Check(true, name); return; } throw new InvalidOperationException("Accepted invalid input: " + name); }
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "DoomLauncher expansion " + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var a = await Create(Path.Combine(root, "Installation"));
            await Personal(a); await Metadata(a); await Maps(root); await Saves(a); await Network(root); await NativeLaunch(a);
            await RemovedSynchronization(a);
            LayoutPolicy();
            VerifyLocalizationCatalogs();
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    private static void VerifyLocalizationCatalogs()
    {
        var catalogs = UiLocalization.Catalogs;
        var english = catalogs["en-US"];
        var allKeys = catalogs.Values.SelectMany(catalog => catalog.Keys).Distinct(StringComparer.Ordinal).ToArray();
        static IEnumerable<string> Placeholders(string value) => System.Text.RegularExpressions.Regex
            .Matches(value, @"(?<!\{)\{(\d+)(?:[:,}])").Select(match => match.Groups[1].Value).Distinct().Order();

        foreach (var (language, catalog) in catalogs)
        {
            var missing = allKeys.Where(key => !catalog.TryGetValue(key, out var value)
                || string.IsNullOrWhiteSpace(value)).ToArray();
            Check(missing.Length == 0, $"{language}: {allKeys.Length} explicit translations. Missing: {string.Join(", ", missing)}");
            var formatMismatches = allKeys.Where(key => !Placeholders(english[key]).SequenceEqual(Placeholders(catalog[key]))).ToArray();
            Check(formatMismatches.Length == 0, $"{language}: matching format placeholders. Mismatches: {string.Join(", ", formatMismatches)}");
            foreach (var key in allKeys.Where(key => Placeholders(english[key]).Any()))
                _ = CompositeFormat.Parse(catalog[key]);
        }

        Check(new[] { "Filter", "NewImportBadge", "GeneratorChoiceWeak", "ModeTeamplay" }.All(english.ContainsKey),
            "UI and generator keys cannot leak as untranslated identifiers");
    }
    public static async Task PrepareUiAsync(string root)
    {
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any()) throw new InvalidOperationException("UI fixture must be empty.");
        var fixture = await Create(root); await new FirstSetupService(new Locator(fixture.Store.DatabasePath), fixture.Library).CompleteWizardAsync();
        await fixture.Library.UpdateGameAsync((await fixture.Library.LoadGameAsync(fixture.Mod.GameFileId)) with { Title = "RC6 Feature Test", Author = "Isolated test fixture" });
        await fixture.Store.SetQueuedAsync(fixture.Mod.GameFileId, true, true);
        await fixture.Library.CreateCollectionAsync("Test collection");
        await File.WriteAllTextAsync(Path.Combine(root, ".ui-test-instance"), "isolated-rc6-fixture");
    }

    private static void LayoutPolicy()
    {
        foreach (var scale in new[] { 1d, 1.25, 1.5, 2d })
            foreach (var pixels in new[] { (1280d,720d), (1920d,1080d), (2560d,1440d), (3840d,2160d) })
            {
                var width = pixels.Item1 / scale; var height = pixels.Item2 / scale;
                var layout = UiLayoutPolicy.ForViewport(width,height);
                Check(layout.InlineDetails == (width >= 1280) && layout.CompactNavigation == (width < 1280),
                    $"DIP layout {pixels.Item1}x{pixels.Item2} at {scale:P0} uses the correct detail/navigation mode");
                Check(UiLayoutPolicy.DialogWidth(width,1000) <= width - 32
                    && UiLayoutPolicy.DialogHeight(height) < height && layout.HeroHeight <= 340,
                    "Dialog and Home sizing remain bounded in the scaling matrix");
                var contentWidth = width - layout.Padding * 2 - (layout.CompactNavigation ? 48 : 240);
                Check(UiLayoutPolicy.StackDiscoverSections(contentWidth) == (contentWidth < 760)
                    && UiLayoutPolicy.DiscoverCollectionsHeight(height) <= height * .37
                    && UiLayoutPolicy.GeneratorColumns(contentWidth) == (contentWidth < 760 ? 1 : contentWidth < 1350 ? 2 : 3),
                    $"Discover and Generate fit the available content area at {scale:P0}");
            }
        foreach (var culture in new[] { "en-US", "de-DE", "fr-FR", "es-ES" })
        {
            var text = new UiLocalization(); text.SetLanguage(culture);
            Check(new[] { "EntryTools", "ClearFilters", "TechnicalDetails", "ActionFailedGuidance", "FilterNoMatches", "ArtworkUnavailable" }
                .All(key => text.Get(key) != key), "Polish workflow labels localized: " + culture);
        }
    }
    public static async Task VerifyUpgradeCopyAsync(string source, string destination)
    {
        if (File.Exists(destination)) throw new InvalidOperationException("Upgrade test destination must not exist.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        await using (var original = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        await using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString()))
        { await original.OpenAsync(); await copy.OpenAsync(); original.BackupDatabase(copy); }
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString()); await db.OpenAsync();
        var tables = new[] { "GameFiles", "Files", "SourcePorts", "IWads", "Tags", "TagMapping", "Stats", "Configuration", "WinUI_GameState", "WinUI_IdGamesMetadata", "WinUI_IwadMetadata", "WinUI_SourcePortCapabilities" };
        async Task<string> SnapshotTable(string table)
        {
            await using var command = db.CreateCommand(); command.CommandText = $"SELECT * FROM [{table}] ORDER BY rowid;";
            var rows = new List<object[]>(); await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) { var values = new object[reader.FieldCount]; reader.GetValues(values); rows.Add(values.Select(value => value is DBNull ? null! : value).ToArray()); }
            return JsonSerializer.Serialize(rows);
        }
        var before = new Dictionary<string, string>(); foreach (var table in tables) before[table] = await SnapshotTable(table);
        await WinUiDatabaseSchema.EnsureAsync(db, default);
        foreach (var table in tables) Check(await SnapshotTable(table) == before[table], "RC5 → RC6 migration preserves existing " + table + " values (isolated database copy)");
        await using var check = db.CreateCommand(); check.CommandText = "PRAGMA quick_check;"; Check(Convert.ToString(await check.ExecuteScalarAsync()) == "ok", "Upgraded database passes SQLite integrity check");
    }
    private static async Task<Fixture> Create(string root)
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), path);
        var locator = new Locator(path); var library = new SqliteNativeLibraryService(locator); await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();
        var source = Path.Combine(root, "input.zip"); using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
        { using var writer = new StreamWriter(zip.CreateEntry("map.wad").Open()); writer.BaseStream.Write(Wad(("MAP01", []), ("TEXTMAP", Encoding.UTF8.GetBytes("namespace=\"zdoom\"; vertex { x=0; y=0; } vertex { x=128; y=128; } linedef { v1=0; v2=1; } thing { type=3001; } sector { special=9; }")), ("ENDMAP", []))); }
        var mod = await library.ImportAsync(source); return new(root, library, new(locator), mod);
    }
    private static async Task<MetadataSnapshot> Snapshot(Fixture fixture)
    { await using var db = await fixture.Store.OpenAsync(); return await LibraryFeatureStore.CaptureMetadataAsync(db, null, fixture.Mod.GameFileId, default); }
    private static async Task Personal(Fixture a)
    {
        var id = a.Mod.GameFileId; await a.Store.SetRatingAsync(id, 5);
        Check((await a.Store.LoadAsync())[id].Rating == 5 && (await Snapshot(a)).Rating is null or 0, "Personal stars are separate from community rating");
        await Reject(() => a.Store.SetRatingAsync(id, 0), "Personal rating rejects zero"); await Reject(() => a.Store.SetRatingAsync(id, 6), "Personal rating rejects six");
        await a.Store.SetRatingAsync(id, null); Check((await a.Store.LoadAsync())[id].Rating is null, "Personal rating can be cleared");
        await a.Store.SetQueuedAsync(id, true, true); await a.Store.SetQueuedAsync(id, true, true);
        Check((await a.Store.LoadAsync())[id].QueuePosition == 0, "Re-adding queued mod preserves its position");
        await a.Store.ReorderQueueAsync([id]); await Reject(() => a.Store.ReorderQueueAsync([]), "Stale queue reorder is rejected");
        await a.Library.SetGameFinishedAsync(id, true); Check((await a.Store.LoadAsync())[id].QueuePosition is null, "Finishing a mod optionally removes it from Play later");
        await a.Library.SetGameFinishedAsync(id, false); await a.Store.RecordValidatedMapsAsync(id, new HashSet<string> { "map01" });
        Check((await a.Store.LoadAsync())[id].CompletedMaps.Contains("MAP01"), "Per-map progress is case-insensitive and persistent");
        await a.Store.RecordValidatedMapsAsync(id, new HashSet<string> { "MAP01" }); Check((await a.Store.LoadAsync())[id].CompletedMaps.Count == 1, "Repeated engine validation is idempotent");
        var before = await a.Library.LoadGameAsync(id);
        await Reject(() => a.Store.ApplyBulkEditAsync(new HashSet<int> { id, int.MaxValue }, new(null, false, null, false, true, new HashSet<int>(), new HashSet<int>())), "Bulk edit is all-or-nothing when an entry disappears");
        await using (var db = await a.Store.OpenAsync()) { await using var command = db.CreateCommand(); command.CommandText = "SELECT Finished FROM WinUI_GameState WHERE GameFileID=$id"; command.Parameters.AddWithValue("$id", id); Check(Convert.ToInt32(await command.ExecuteScalarAsync()) == 0, "Failed bulk edit rolls back earlier finished changes"); }
        await Reject(() => a.Store.ApplyBulkEditAsync(new HashSet<int> { id }, new(int.MaxValue, true, null, false, null, new HashSet<int>(), new HashSet<int>())), "Bulk edit rejects a removed source port definition");
        await a.Library.CreateCollectionAsync("Expansion collection"); var tag = (await a.Library.LoadGameCollectionsAsync(id)).Collections.First(item => item.Name == "Expansion collection");
        await a.Store.ApplyBulkEditAsync(new HashSet<int> { id }, new(null, true, null, true, true, new HashSet<int> { tag.TagId }, new HashSet<int>()));
        Check((await a.Library.LoadGameCollectionsAsync(id)).SelectedTagIds.Contains(tag.TagId), "Bulk edit assigns collections atomically");
        await a.Library.SetGameFinishedAsync(id, false);
    }
    private static async Task Metadata(Fixture a)
    {
        var id = a.Mod.GameFileId; var initial = await a.Library.LoadGameAsync(id);
        await a.Library.UpdateGameAsync(initial with { Title = "Protected title", Author = "Protected author" });
        await a.Store.SetLocksAsync(id, new HashSet<string> { "Title" });
        var item = new IdGamesItem { Id = 667, Title = "Remote title", Author = "Remote author", Description = "Remote description", FileName = "input.zip", Directory = "levels/doom2/", Rating = 4.5, ReleaseDate = new DateTime(2001, 2, 3) };
        await a.Library.UpdateGameFromIdGamesAsync(id, item, default, new HashSet<string> { "Title", "Author", "Maps" });
        var snapshot = await Snapshot(a);
        Check(snapshot.Title == "Protected title" && snapshot.Author == "Remote author" && snapshot.MapCount == 1, "Metadata preview applies selected fields and honors persistent locks");
        Check(snapshot.Description != "Remote description" && snapshot.Rating is null or 0, "Unselected metadata fields are retained");
        var change = (await a.Store.LoadHistoryAsync(id)).First();
        await a.Store.UndoMetadataAsync(change.Id);
        Check((await Snapshot(a)).Author == "Protected author" && (await Snapshot(a)).IdGamesId is null, "Metadata undo restores values and the previous idgames link");
        await Reject(() => a.Store.UndoMetadataAsync(change.Id), "Metadata undo cannot run twice");
        await a.Library.UpdateGameFromIdGamesAsync(id, item); var stale = (await a.Store.LoadHistoryAsync(id)).First();
        await a.Library.UpdateGameAsync((await a.Library.LoadGameAsync(id)) with { Description = "Newer edit" });
        await Reject(() => a.Store.UndoMetadataAsync(stale.Id), "Metadata undo never overwrites a newer edit");
        await a.Store.SetLocksAsync(id, new HashSet<string>());
    }
    private static byte[] Wad(params (string Name, byte[] Bytes)[] lumps)
    {
        using var data = new MemoryStream(); using var output = new BinaryWriter(data); output.Write("PWAD"u8); output.Write(lumps.Length); output.Write(0);
        var offsets = new List<int>(); foreach (var lump in lumps) { offsets.Add((int)data.Position); output.Write(lump.Bytes); }
        var directory = (int)data.Position;
        for (var i = 0; i < lumps.Length; i++) { output.Write(offsets[i]); output.Write(lumps[i].Bytes.Length); output.Write(Encoding.ASCII.GetBytes(lumps[i].Name.PadRight(8, '\0')[..8])); }
        data.Position = 8; output.Write(directory); return data.ToArray();
    }
    private static async Task Maps(string root)
    {
        var vertices = new byte[8]; BinaryPrimitives.WriteInt16LittleEndian(vertices.AsSpan(4), 128); BinaryPrimitives.WriteInt16LittleEndian(vertices.AsSpan(6), 128);
        var lines = new byte[14]; BinaryPrimitives.WriteUInt16LittleEndian(lines.AsSpan(2), 1);
        var things = new byte[20]; BinaryPrimitives.WriteUInt16LittleEndian(things.AsSpan(6), 3001); BinaryPrimitives.WriteUInt16LittleEndian(things.AsSpan(16), 2001);
        var sectors = new byte[26]; BinaryPrimitives.WriteUInt16LittleEndian(sectors.AsSpan(22), 9);
        var path = Path.Combine(root, "classic.wad"); await File.WriteAllBytesAsync(path, Wad(("MAP01", []), ("THINGS", things), ("LINEDEFS", lines), ("VERTEXES", vertices), ("SECTORS", sectors), ("MAPINFO", Encoding.UTF8.GetBytes("map MAP01 \"Readable title\" { }"))));
        var map = (await MapBrowserService.ReadAsync(path, true)).Single();
        Check(map.Name == "MAP01" && map.Title == "Readable title" && map.Vertices.Count == 2 && map.Lines.Count == 1 && map.StandardMonsters == 1 && map.StandardItems == 1 && map.Secrets == 1, "Classic map browser extracts geometry, titles and conservative counts");
        Check((await MapBrowserService.ReadAsync(path, false)).Single().StandardMonsters is null, "Non-Doom actor counts are not guessed");
        var image = await MapBrowserService.RenderPreviewAsync(map);
        Check(image.Length > 100 && image[0] == 137 && image[1] == (byte)'P' && image[2] == (byte)'N' && image[3] == (byte)'G',
            "Automap preview renders a PNG in memory");
        var udmf = "namespace=\"zdoom\"; /* test */ vertex { x=0; y=0; } vertex { x=64.5; y=128; } linedef { v1=0; v2=1; twosided=true; } thing { type=3001; } sector { secret=true; }";
        await File.WriteAllBytesAsync(path, Wad(("E1M1", []), ("TEXTMAP", Encoding.UTF8.GetBytes(udmf)), ("ENDMAP", [])));
        map = (await MapBrowserService.ReadAsync(path, true)).Single(); Check(map.Format == "UDMF" && map.Vertices[1].X == 64.5 && map.Lines[0].TwoSided && map.Secrets == 1, "UDMF geometry and secret flags are supported");
        await File.WriteAllBytesAsync(path, Wad(("E1M1", []), ("TEXTMAP", Encoding.UTF8.GetBytes(udmf.Replace("v2=1", "v2=1.5"))), ("ENDMAP", [])));
        await Reject(() => MapBrowserService.ReadAsync(path, true), "UDMF rejects fractional vertex indices");
        var namedMap = Wad(("MAP01\0xx", []), ("THINGS\0x", things), ("LINEDEFS", lines), ("VERTEXES", vertices), ("SECTORS", sectors));
        var package = Path.Combine(root, "packaged-maps.zip");
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            await using (var entry = archive.CreateEntry("maps/MAP03.wad").Open())
                await entry.WriteAsync(namedMap);
            await using (var entry = archive.CreateEntry("__MACOSX/._maps.wad").Open())
                await entry.WriteAsync("AppleDouble"u8.ToArray());
            using (var stream = new StreamWriter(archive.CreateEntry("MAPINFO.txt").Open()))
                await stream.WriteLineAsync("include \"mapinfo/levels.txt\"");
            using (var stream = new StreamWriter(archive.CreateEntry("mapinfo/levels.txt").Open()))
                await stream.WriteLineAsync("map MAP03 lookup MAP3_TITLE");
            using (var stream = new StreamWriter(archive.CreateEntry("LANGUAGE.base").Open()))
                await stream.WriteLineAsync("MAP3_TITLE = \"Included title\";");
        }
        var scan = await MapBrowserService.ReadWithDiagnosticsAsync(package, true);
        map = scan.Maps.Single();
        Check(scan.Warnings.Count == 0 && map.Name == "MAP03" && map.Title == "Included title" && map.Lines.Count == 1,
            "Packaged maps use their path slot, resolve included language titles, and ignore AppleDouble files");
        var wrapper = Path.Combine(root, "misnamed-map-container.zip");
        using (var archive = ZipFile.Open(wrapper, ZipArchiveMode.Create))
            archive.CreateEntryFromFile(package, "package.wad");
        Check((await MapBrowserService.ReadAsync(wrapper, true)).Single().Title == "Included title",
            "Map browser opens a ZIP payload with a WAD extension");
        var doom64 = Wad(("MAP01", []), ("THINGS", new byte[14]), ("LINEDEFS", new byte[16]),
            ("VERTEXES", new byte[8]), ("SECTORS", new byte[24]), ("LEAFS", []), ("LIGHTS", []));
        await File.WriteAllBytesAsync(path, Wad(("MAP04", doom64)));
        map = (await MapBrowserService.ReadAsync(path, false)).Single();
        Check(map.Name == "MAP04" && map.Format == "Doom 64" && map.Things == 1 && map.Lines.Count == 1,
            "Doom 64 map WADs embedded as lumps retain their outer map slot and geometry");
        await File.WriteAllBytesAsync(path, "PWAD\xff"u8.ToArray()); await Reject(() => MapBrowserService.ReadAsync(path, true), "Malformed WAD geometry is rejected");
    }
    private static void Save(string path, string title)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create); using var output = new StreamWriter(archive.CreateEntry("info.json").Open());
        output.Write(JsonSerializer.Serialize(new Dictionary<string, string> { ["Title"] = title, ["Current Map"] = "MAP01", ["Engine"] = "GZDoom" }));
    }
    private static async Task Saves(Fixture a)
    {
        var engine = Path.Combine(a.Root, "gzdoom.exe"); var iwad = Path.Combine(a.Root, "own.wad"); await File.WriteAllTextAsync(engine, "fixture engine"); await File.WriteAllTextAsync(iwad, "fixture base game");
        var context = await SaveGameService.PrepareAsync(a.Root, a.Mod.FileName, a.Mod.DestinationPath, engine, "GZDoom", iwad, [a.Mod.DestinationPath], "", default);
        var path = Path.Combine(context.Directory, "save0.zds"); Save(path, "The test save"); await SaveGameService.RecordSessionAsync(context);
        var saves = await SaveGameService.LoadAsync(a.Root, a.Mod.FileName, context.Metadata.GameHash);
        Check(saves.Count == 1 && saves[0].Title == "The test save" && saves[0].Map == "MAP01" && saves[0].Metadata?.EngineHash == context.Metadata.EngineHash, "Save browser reads titles, map and recorded engine fingerprint");
        await SaveGameService.ValidateResumeAsync(context, path, false, default);
        Check(SaveGameService.BuildLoadGameArgument(context.Directory, path) == "save0.zds",
            "Loadgame is relative to savedir, never a duplicated Windows absolute path");
        var sibling = Path.Combine(Path.GetDirectoryName(context.Directory)!, "imported", "save with spaces.zds");
        var relative = SaveGameService.BuildLoadGameArgument(context.Directory, sibling);
        Check(!Path.IsPathFullyQualified(relative) && Path.GetFullPath(Path.Combine(context.Directory, relative)) == sibling,
            "Relative loadgame paths preserve managed sibling folders and spaces");
        await Reject(() => SaveGameService.ValidateResumeAsync(context with { Metadata = context.Metadata with { LaunchFingerprint = "changed" } }, path, false, default), "Resume rejects changed launch environment without confirmation");
        var backup = await SaveGameService.BackupAsync(a.Root, context.Directory); File.Delete(path); Save(path, "Changed save");
        await SaveGameService.RestoreBackupAsync(a.Root, backup!); Check((await SaveGameService.ReadEntryAsync(path)).Title == "The test save", "Save backup restores verified content and preserves pre-overwrite snapshot");
        await File.AppendAllTextAsync(Path.Combine(backup!, "save0.zds"), "damaged"); await Reject(() => SaveGameService.RestoreBackupAsync(a.Root, backup!), "Corrupt save backup is rejected before replacing files");
        var outside = Path.Combine(a.Root, "old.zds"); Save(outside, "Imported save");
        await Reject(() => SaveGameService.ValidateResumeAsync(context, outside, true, default), "Unmanaged save must be imported explicitly");
        var imported = await SaveGameService.ImportAsync(a.Root, outside, a.Mod.FileName, context.Metadata.GameHash);
        Check(File.Exists(outside) && (await SaveGameService.ReadSidecarAsync(imported))?.Imported == true, "Save import retains original and marks unknown compatibility");
    }
    private static byte[] ServerPayload(uint nonce)
    {
        using var buffer = new MemoryStream(); using var output = new BinaryWriter(buffer); void Text(string text) { output.Write(Encoding.UTF8.GetBytes(text)); output.Write((byte)0); }
        output.Write(nonce); Text("3.2"); output.Write(1u | 8 | 16 | 32 | 64 | 128 | 512 | 1024 | 2048 | 0x80000 | 0x80000000);
        Text("Test server"); Text("MAP01"); output.Write((byte)8); output.Write((byte)4); output.Write((byte)1); Text("test.wad"); output.Write(new byte[] { 0, 0, 0 }); Text("doom2.wad"); output.Write((byte)0); output.Write((byte)0); output.Write((byte)2);
        output.Write(5u); output.Write((byte)1); Text(new string('a', 32)); Text("Cooperative"); return buffer.ToArray();
    }
    private sealed class Starter : IProcessStarter
    {
        public System.Diagnostics.ProcessStartInfo? Info;
        public IGameLaunchSession Start(System.Diagnostics.ProcessStartInfo info) { Info = info; return new Session(); }
        private sealed class Session : IGameLaunchSession { public int ProcessId => 667; public Task WaitForExitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask; }
    }
    private static async Task NativeLaunch(Fixture a)
    {
        var iwadPath = Path.Combine(a.Root, "base.wad"); await File.WriteAllBytesAsync(iwadPath, Wad(("TITLEPIC", [])));
        var iwad = await a.Library.ImportAsync(iwadPath);
        await a.Library.SaveIwadAsync(new(null, "Fixture base", iwad.FileName, "DOOM2.WAD"), useAsDefault: true);
        var portDirectory = Path.Combine(a.Root, "Data", "Sourceports", "gzdoom"); Directory.CreateDirectory(portDirectory);
        await File.WriteAllTextAsync(Path.Combine(portDirectory, "gzdoom.exe"), "fixture; never executed");
        await a.Library.SaveSourcePortAsync(new(null, "Fixture GZDoom", portDirectory, "gzdoom.exe", ".wad,.pk3", "-file", "+exec unwanted.cfg", ScreenshotSupport: "None"), useAsDefault: true);
        var definitions = await a.Library.LoadLauncherDefinitionsAsync(); var sp = definitions.SourcePorts.Single(); var iw = definitions.Iwads.Single();
        var starter = new Starter(); var launcher = new NativeGameLaunchService(new Locator(a.Store.DatabasePath), starter);
        await a.Library.UpdateGameAsync((await a.Library.LoadGameAsync(a.Mod.GameFileId)) with { SourcePortId = sp.SourcePortId });
        Check(!(await MapTrackingService.LoadCompatibleGameIdsAsync(a.Store.DatabasePath)).Contains(a.Mod.GameFileId),
            "Tracking UI excludes engine labels without a compatible API");
        using (var zip = ZipFile.Open(Path.Combine(portDirectory, "gzdoom.pk3"), ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("zscript/doombase.zs").Open())) writer.Write("native readonly LevelInfo info; native readonly int clusterflags;");
            using (var writer = new StreamWriter(zip.CreateEntry("zscript/events.zs").Open())) writer.Write("UiTick() NextMap OnEngineInitialize()");
        }
        Check((await MapTrackingService.LoadCompatibleGameIdsAsync(a.Store.DatabasePath)).Contains(a.Mod.GameFileId),
            "Tracking UI includes a compatible assigned engine");
        await a.Library.UpdateGameAsync((await a.Library.LoadGameAsync(a.Mod.GameFileId)) with { SourcePortId = null });
        var defaults = await a.Library.LoadSettingsAsync();
        Check(defaults.DefaultSourcePortId == sp.SourcePortId && defaults.DefaultIwadId == iw.IwadId,
            "Setup can persist the default source port and game as part of saving each definition");
        var catalog = await new SqliteLibraryCatalog(new Locator(a.Store.DatabasePath), new UiLocalization()).LoadAsync();
        Check(catalog.Entries.Single(entry => entry.GameFileId == a.Mod.GameFileId).SourcePort.Contains("Default"),
            "Catalog distinguishes an effective default source port from a missing assignment");
        Check((await MapTrackingService.LoadCompatibleGameIdsAsync(a.Store.DatabasePath)).Contains(a.Mod.GameFileId),
            "Tracking UI resolves Automatic through the configured default engine");
        await a.Library.SaveSourcePortAsync(sp with { Directory = "Data/Sourceports/missing" });
        Check(!(await MapTrackingService.LoadCompatibleGameIdsAsync(a.Store.DatabasePath)).Contains(a.Mod.GameFileId),
            "Tracking UI hides progress when the configured executable is missing");
        await a.Library.SaveSourcePortAsync(sp);
        await using (var db = await a.Store.OpenAsync())
        {
            await using var command = db.CreateCommand(); command.CommandText = "DELETE FROM WinUI_MapProgress; INSERT INTO WinUI_MapProgress(GameFileID,MapName,Finished,UpdatedUtc) VALUES($id,'MAP02',1,'legacy');";
            command.Parameters.AddWithValue("$id", a.Mod.GameFileId); await command.ExecuteNonQueryAsync();
        }
        Check((await a.Store.LoadAsync())[a.Mod.GameFileId].CompletedMaps.Count == 0, "Legacy manual map flags are retained but never counted as automatically validated");
        var launched = await launcher.LaunchAsync(new(a.Mod.GameFileId, "Fixture", Map: "MAP01"));
        Check(starter.Info!.ArgumentList.Contains("-savedir") && starter.Info.ArgumentList.Contains("-warp"), "Native launch applies managed saves and explicit map selection");
        var arguments = starter.Info.ArgumentList.ToList(); var logPath = arguments[arguments.IndexOf("+logfile") + 1];
        var sessionToken = arguments[arguments.IndexOf("dl667_track_session") + 1];
        Check(arguments.Count(argument => argument == "-file") == 1 && arguments.Any(argument => argument.EndsWith("dl667-map-tracker-v1.pk3")),
            "Compatible single-player launch loads built-in tracker without replacing the mod stack");
        using (var helper = ZipFile.OpenRead(arguments.Single(argument => argument.EndsWith("dl667-map-tracker-v1.pk3"))))
        using (var script = new StreamReader(helper.GetEntry("ZSCRIPT")!.Open()))
        {
            var source = await script.ReadToEndAsync();
            Check(source.Contains("override void OnEngineInitialize()") && source.Contains("String SessionToken;")
                && source.Split("CVar.FindCVar('dl667_track_session')").Length == 2
                && !source[source.IndexOf("void Report()", StringComparison.Ordinal)..].Contains("session.GetString()"),
                "Tracker captures the launch token once before save CVars restore and never re-reads it during reporting");
        }
        await File.WriteAllLinesAsync(logPath, new[] { $"DL667_TRACK_V1|{sessionToken}|ready", $"DL667_TRACK_V1|{sessionToken}|complete|MAP01", $"DL667_TRACK_V1|{sessionToken}|complete|MAP02" });
        await launched.Session.WaitForExitAsync();
        Check((await a.Store.LoadAsync())[a.Mod.GameFileId].CompletedMaps.SetEquals(new[] { "MAP01" }),
            "Native session imports only verified, session-matched maps belonging to the launched archive");
        var parsed = MapTrackingService.ParseCompletions(new[] { "DL667_TRACK_V1|other|ready", "DL667_TRACK_V1|session|complete|MAP01", "DL667_TRACK_V1|session|ready", "DL667_TRACK_V1|other|complete|MAP01", "prefix DL667_TRACK_V1|session|complete|MAP01", "DL667_TRACK_V1|session|complete|../evil" }, "session", new HashSet<string> { "MAP01" });
        Check(parsed.Count == 0, "Tracker rejects stale sessions, missing handshake, embedded markers and invalid map names");
        var changedArchive = Path.Combine(a.Root, "changed-tracker-input.wad"); await File.WriteAllTextAsync(changedArchive, "original");
        var changedContext = new MapTrackingContext("unused", Path.Combine(a.Root, "changed-tracker.log"), "session", changedArchive,
            await SaveGameService.HashAsync(changedArchive), new HashSet<string> { "MAP03" });
        await File.WriteAllLinesAsync(changedContext.LogPath, new[] { "DL667_TRACK_V1|session|ready", "DL667_TRACK_V1|session|complete|MAP03" });
        await File.WriteAllTextAsync(changedArchive, "replaced archive"); await MapTrackingService.ImportAsync(changedContext, a.Store, a.Mod.GameFileId);
        Check(!(await a.Store.LoadAsync())[a.Mod.GameFileId].CompletedMaps.Contains("MAP03"), "Tracker never credits a replaced archive using evidence from the previous file");
        var resumePath = Path.Combine(arguments[arguments.IndexOf("-savedir") + 1], "fixture save.zds"); Save(resumePath, "Resume fixture");
        launched = await launcher.LaunchAsync(new(a.Mod.GameFileId, "Resume fixture", SourcePortId: sp.SourcePortId, IwadId: iw.IwadId,
            SaveGamePath: resumePath, AllowUnverifiedSave: true));
        var resumeArguments = starter.Info!.ArgumentList.ToList();
        Check(resumeArguments[resumeArguments.IndexOf("-loadgame") + 1] == "fixture save.zds",
            "Native resume passes the validated save relative to its savedir");
        await launched.Session.WaitForExitAsync();
        launched = await launcher.LaunchAsync(new(iwad.GameFileId, "Network fixture", SourcePortId: sp.SourcePortId, IwadId: iw.IwadId,
            Multiplayer: new("join", "127.0.0.1", Mods: [new(a.Mod.GameFileId, "map.wad")])));
        Check(starter.Info!.ArgumentList.Contains("-join") && !starter.Info.ArgumentList.Contains("+exec") && starter.Info.ArgumentList.Any(value => value.EndsWith("map.wad")), "Multiplayer uses ordered explicit archive entries and excludes saved extra arguments");
        Check(!starter.Info.ArgumentList.Any(value => value.EndsWith("dl667-map-tracker-v1.pk3")), "Multiplayer never injects a single-player completion tracker");
        await launched.Session.WaitForExitAsync();
        await VerifyZDoomSessionStatisticsAsync(a, launcher, starter, sp, iw.IwadId!.Value, portDirectory);
        await VerifyModLoadOrderAsync(a, launcher, starter, sp.SourcePortId!.Value, iw.IwadId.Value);
    }

    private static async Task VerifyModLoadOrderAsync(Fixture a, NativeGameLaunchService launcher, Starter starter, int portId, int iwadId)
    {
        var resourcesPath = Path.Combine(a.Root, "resource-addon.wad");
        var patchPath = Path.Combine(a.Root, "graphics-addon.zip");
        await File.WriteAllBytesAsync(resourcesPath, Wad(("TEXTURE1", [1])));
        using (var zip = ZipFile.Open(patchPath, ZipArchiveMode.Create))
        using (var entry = zip.CreateEntry("graphics-addon.wad").Open())
            entry.Write(Wad(("TITLEPIC", [2])));
        var resources = await a.Library.ImportAsync(resourcesPath);
        var patch = await a.Library.ImportAsync(patchPath);
        await using (var connection = await a.Store.OpenAsync())
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE GameFiles SET SettingsFiles = $file WHERE GameFileID = $id;";
            command.Parameters.AddWithValue("$file", patch.FileName);
            command.Parameters.AddWithValue("$id", a.Mod.GameFileId);
            await command.ExecuteNonQueryAsync();
        }

        var request = new GameLaunchRequest(a.Mod.GameFileId, "Fixture stack", portId, iwadId,
            ModLoadOrder: [resources.GameFileId, a.Mod.GameFileId, patch.GameFileId]);
        var previousProcess = starter.Info;
        var preview = await launcher.PreviewAsync(request with { Map = "MAP02", Skill = "4" });
        Check(ReferenceEquals(starter.Info, previousProcess) && preview.Map == "MAP02" && preview.Skill == "4",
            "Preview resolves the requested map and skill without starting a process");
        var launched = await launcher.LaunchAsync(request);
        var wadOrder = starter.Info!.ArgumentList.Where(path => path.EndsWith(".wad", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileName).ToArray();
        Check(wadOrder.SequenceEqual(preview.Files.Prepend(preview.Game)),
            "Preview order matches the launched IWAD, archive member and staged mods");
        Check(wadOrder.SequenceEqual(new[] { "base.wad", "resource-addon.wad", "map.wad", "graphics-addon.wad" }),
            "Native launch respects the staged order around the main mod and loads a configured add-on only once");
        await launched.Session.WaitForExitAsync();
        await Reject(() => launcher.LaunchAsync(request with { ModLoadOrder = [a.Mod.GameFileId, patch.GameFileId, patch.GameFileId] }),
            "Native launch rejects duplicate mod IDs in a staged load order");
    }

    private static async Task VerifyZDoomSessionStatisticsAsync(Fixture a, NativeGameLaunchService launcher, Starter starter,
        NativeSourcePortDefinition port, int iwadId, string portDirectory)
    {
        await a.Library.SaveSourcePortAsync(port with { ScreenshotSupport = "Configured", StatisticsAdapter = "ZDoomSave" });
        await a.Library.UpdateSettingsAsync((await a.Library.LoadSettingsAsync()) with { ImportScreenshots = true });
        var launched = await launcher.LaunchAsync(new(a.Mod.GameFileId, "Save statistics", SourcePortId: port.SourcePortId, IwadId: iwadId));
        var arguments = starter.Info!.ArgumentList.ToList();
        var saveDirectory = arguments[arguments.IndexOf("-savedir") + 1];

        void WriteSave(string fileName, string globals)
        {
            var path = Path.Combine(saveDirectory, fileName);
            Save(path, fileName);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            using var json = new StreamWriter(zip.CreateEntry("globals.json").Open());
            json.Write(globals);
        }

        WriteSave("01-uzdoom-string.zds", """
            {"servercvars":{"skill":"2"},"statistics":{"levels":[null,{"levelname":"MAP01","killcount":"12","totalkills":30,"leveltime":"140"}]}}
            """);
        WriteSave("02-zdoom-number.zds", """
            {"servercvars":{"skill":1},"statistics":{"levels":[{"levelname":"MAP02","killcount":8,"totalkills":"10","leveltime":70}]}}
            """);
        WriteSave("03-unreadable-statistics.zds", """{"statistics":[]}""");
        await File.WriteAllBytesAsync(Path.Combine(portDirectory, "session-screenshot.png"), [0x89, 0x50, 0x4e, 0x47]);

        await launched.Session.WaitForExitAsync();
        var media = await a.Library.LoadGameMediaAsync(a.Mod.GameFileId);
        Check(media.Screenshots.Count == 1 && File.Exists(media.Screenshots[0].FullPath),
            "The session imports screenshots after reading ZDoom save statistics");
        await using var db = await a.Store.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT MapName, Skill, KillCount, TotalKills, LevelTime FROM Stats WHERE GameFileID=$id ORDER BY MapName";
        command.Parameters.AddWithValue("$id", a.Mod.GameFileId);
        await using var rows = await command.ExecuteReaderAsync();
        var recorded = new List<(string Map, int Skill, int Kills, int Total, double Seconds)>();
        while (await rows.ReadAsync()) recorded.Add((rows.GetString(0), rows.GetInt32(1), rows.GetInt32(2), rows.GetInt32(3), rows.GetDouble(4)));
        Check(recorded.SequenceEqual(new[] { ("MAP01", 3, 12, 30, 4d), ("MAP02", 2, 8, 10, 2d) }),
            "The session imports numeric and quoted ZDoom statistics and skips malformed records");
    }
    private static byte[] Reply(byte[] payload)
    { var data = new byte[payload.Length + 4]; BinaryPrimitives.WriteUInt32LittleEndian(data, 5660023); payload.CopyTo(data, 4); return ZandronumHuffman.Encode(data); }
    private static byte[] Segment(byte[] payload, int number, int count, int offset, int size)
    { using var stream = new MemoryStream(); using var output = new BinaryWriter(stream); output.Write(5660032u); output.Write((byte)number); output.Write((byte)count); output.Write((ushort)offset); output.Write((ushort)size); output.Write((ushort)payload.Length); output.Write(payload, offset, size); return ZandronumHuffman.Encode(stream.ToArray()); }
    internal static async Task VerifyLocalEngineAsync(string engine, string iwadArchive)
    {
        var root = Path.Combine(Path.GetTempPath(), "DL667-zandronum-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var iwad = Path.Combine(root, "doom2.wad");
        using (var archive = ZipFile.OpenRead(iwadArchive))
            archive.Entries.Single(entry => Path.GetFileName(entry.FullName).Equals("doom2.wad", StringComparison.OrdinalIgnoreCase)).ExtractToFile(iwad);
        IPEndPoint endpoint;
        using (var binding = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            endpoint = (IPEndPoint)binding.Client.LocalEndPoint!;
        var info = new System.Diagnostics.ProcessStartInfo(engine) { WorkingDirectory = root, UseShellExecute = false,
            CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden };
        foreach (var argument in new[] { "-iwad", iwad, "-noautoload", "-config", Path.Combine(root, "engine.ini"),
            "-ip", IPAddress.Loopback.ToString(), "+logfile", Path.Combine(root, "engine.log"), "+sv_hostname", "DL667 test fixture" })
            info.ArgumentList.Add(argument);
        foreach (var argument in MultiplayerService.BuildLaunchArguments(engine, new("host", null, endpoint.Port)))
            info.ArgumentList.Add(argument);
        info.ArgumentList.Add("+sv_broadcast"); info.ArgumentList.Add("0");
        using var process = System.Diagnostics.Process.Start(info) ?? throw new IOException("Could not start isolated Zandronum.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            while (!process.HasExited)
            {
                try
                {
                    var server = await MultiplayerService.QueryServerAsync(endpoint, timeout.Token);
                    Check(server.Name == "DL667 test fixture" && server.Iwad.Equals("doom2.wad", StringComparison.OrdinalIgnoreCase),
                        "Real Zandronum accepts the launcher host arguments and reports the required IWAD over local UDP");
                    Console.WriteLine($"ENGINE {server.Version} · {server.Iwad} · {root}");
                    return;
                }
                catch (Exception error) when (error is TimeoutException or SocketException)
                {
                    await Task.Delay(300, timeout.Token);
                }
            }
            throw new IOException($"Zandronum exited without a server response. Fixture: {root}");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(); // Only the process created for this disposable fixture.
                await process.WaitForExitAsync();
            }
        }
    }

    private static async Task Network(string root)
    {
        var payload = ServerPayload(667); var endpoint = new IPEndPoint(IPAddress.Loopback, 10666);
        var server = MultiplayerService.ParseServerPayload(payload, endpoint, 667, 15);
        Check(server.Name == "Test server" && server.Players == 2 && server.MaximumPlayers == 4 && server.Files.Single().Md5 == new string('a', 32) && server.GameMode == "Cooperative", "Zandronum protocol parses players, IWAD, required files and hashes");
        var browserServers = new[] {
            server with { Name = "Alpha", Players = 2, MaximumPlayers = 8, Ping = 20 },
            server with { Name = "Beta", Endpoint = new(IPAddress.Loopback, 10667), Players = 10, MaximumPlayers = 10, Ping = 100 },
            server with { Name = "Empty", Endpoint = new(IPAddress.Loopback, 10668), Players = 0, Ping = 5 } };
        var sorted = MultiplayerBrowserQuery.Apply(browserServers, "", false, false, ServerSortColumn.Players, false);
        Check(sorted.Select(item => item.Players).SequenceEqual(new[] { 0, 2, 10 }), "Browser player sorting is numeric");
        sorted = MultiplayerBrowserQuery.Apply(browserServers, "", false, false, ServerSortColumn.Ping, false);
        Check(sorted.Select(item => item.Ping).SequenceEqual(new long[] { 5, 20, 100 }), "Browser ping sorting is numeric");
        Check(MultiplayerBrowserQuery.Apply(browserServers, "ALPHA map01 doom2", false, false, ServerSortColumn.Name, false).Single().Name == "Alpha",
            "Server search matches all terms across independent columns without case sensitivity");
        Check(MultiplayerBrowserQuery.Apply(browserServers, "", true, true, ServerSortColumn.Name, false).Single().Name == "Alpha",
            "Server filters exclude empty and full servers independently");
        Check(MultiplayerBrowserQuery.Apply(browserServers, "missing", false, false, ServerSortColumn.Name, false).Count == 0,
            "Server search returns an explicit empty result");
        await Reject(() => Task.Run(() => MultiplayerService.ParseServerPayload(payload, endpoint, 1, 0)), "Stale server response is rejected");
        var assembler = new MultiplayerService.ServerReplyAssembler(); var half = payload.Length / 2;
        Check(assembler.Add(Segment(payload, 1, 2, half, payload.Length - half)) is null && assembler.Add(Segment(payload, 0, 2, 0, half))!.SequenceEqual(payload), "Segmented server packets reassemble out of order");
        assembler = new(); assembler.Add(Segment(payload, 0, 2, 0, half)); var overlap = assembler;
        await Reject(() => Task.Run(() => overlap.Add(Segment(payload, 1, 2, half - 1, payload.Length - half + 1))), "Overlapping server segments are rejected");
        Check(ZandronumHuffman.Decode(ZandronumHuffman.Encode(payload)).SequenceEqual(payload), "Legacy uncompressed query wire format round-trips");
        // Canonical tree: the leftmost leaf is 128, four zero bits per symbol.
        Check(ZandronumHuffman.Decode(new byte[] { 0, 0 }).SequenceEqual(new byte[] { 128, 128 }), "Native Huffman decoder traverses the canonical protocol tree");
        using (var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            var address = (IPEndPoint)udp.Client.LocalEndPoint!;
            var response = Task.Run(async () => { var request = await udp.ReceiveAsync(); var query = ZandronumHuffman.Decode(request.Buffer); var nonce = BinaryPrimitives.ReadUInt32LittleEndian(query.AsSpan(8)); await udp.SendAsync(Reply(ServerPayload(nonce)), request.RemoteEndPoint); });
            var queried = await MultiplayerService.QueryServerAsync(address, default); await response; Check(queried.Name == "Test server", "UDP query adapter interoperates with local protocol fixture");
        }
        using (var fast = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var slow = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            var first = new TaskCompletionSource<MultiplayerServer>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Answer(UdpClient udp, Task wait)
            {
                var request = await udp.ReceiveAsync(cancellation.Token);
                await wait.WaitAsync(cancellation.Token);
                var nonce = BinaryPrimitives.ReadUInt32LittleEndian(ZandronumHuffman.Decode(request.Buffer).AsSpan(8));
                await udp.SendAsync(Reply(ServerPayload(nonce)), request.RemoteEndPoint, cancellation.Token);
            }
            var responses = Task.WhenAll(Answer(fast, Task.CompletedTask), Answer(slow, release.Task));
            var fastAddress = (IPEndPoint)fast.Client.LocalEndPoint!;
            var search = MultiplayerService.QueryServersAsync([fastAddress, (IPEndPoint)slow.Client.LocalEndPoint!],
                null, cancellation.Token, result => first.TrySetResult(result));
            var arrived = await first.Task.WaitAsync(cancellation.Token);
            Check(arrived.Endpoint.Equals(fastAddress) && !search.IsCompleted, "Multiplayer publishes the fast response while a second UDP probe is still pending");
            release.SetResult();
            Check((await search).Count == 2, "The completed Multiplayer search returns both confirmed servers");
            await responses;
        }
        var launch = MultiplayerService.BuildLaunchArguments("zandronum.exe", new("host", null)); Check(launch.Contains("+sv_updatemaster") && launch.Contains("0"), "LAN host is not advertised on the internet");
        Check(MultiplayerService.BuildLaunchArguments("gzdoom.exe", new("join", "127.0.0.1")).Contains("-join"), "ZDoom-family direct connection uses the native join adapter");
        await Reject(() => MultiplayerService.ResolveAddressAsync("127.0.0.1 +exec exploit.cfg"), "Server addresses cannot inject engine arguments");
        var wad = Path.Combine(root, "download.wad"); await File.WriteAllBytesAsync(wad, Wad(("MAP01", []))); var md5 = Convert.ToHexString(MD5.HashData(await File.ReadAllBytesAsync(wad))).ToLowerInvariant();
        Check(await MultiplayerDownloadService.VerifyAndPrepareAsync(wad, new("test.wad", md5), default) == wad, "Server mod download verifies supplied checksum");
        await Reject(() => MultiplayerDownloadService.VerifyAndPrepareAsync(wad, new("test.wad", new string('0', 32)), default), "Mismatched server download is rejected");
        await Reject(() => MultiplayerDownloadService.VerifyAndPrepareAsync(wad, new("doom2.wad", md5), default), "IWAD downloads are prohibited");
        var zip = Path.Combine(root, "wrapped.zip"); using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) archive.CreateEntryFromFile(wad, "test.wad");
        Check((await MultiplayerDownloadService.VerifyAndPrepareAsync(zip, new("test.wad", md5), default)).EndsWith(".zip"), "Required WAD inside a downloaded archive is verified");
    }
    private static async Task RemovedSynchronization(Fixture fixture)
    {
        await using var db = await fixture.Store.OpenAsync(); await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('WinUI_SyncBaseline','WinUI_FeatureOptions','WinUI_ContentHashes');";
        Check(Convert.ToInt32(await command.ExecuteScalarAsync()) == 0, "Fresh installations do not create retired synchronization tables");
        // Preserve inert data from older versions; removing a feature must not destroy user history.
        command.CommandText = """
            CREATE TABLE WinUI_SyncBaseline(Target TEXT, ContentID TEXT, Payload TEXT, PRIMARY KEY(Target,ContentID));
            CREATE TABLE WinUI_FeatureOptions(Key TEXT PRIMARY KEY, Value TEXT);
            CREATE TABLE WinUI_ContentHashes(FileName TEXT PRIMARY KEY, Length INTEGER, ModifiedTicks INTEGER, Sha256 TEXT);
            INSERT INTO WinUI_SyncBaseline VALUES('fixture','content','retained payload');
            INSERT INTO WinUI_FeatureOptions VALUES('SyncFolder','retained folder');
            INSERT INTO WinUI_ContentHashes VALUES('fixture.zip',1,1,'retained hash');
            """;
        await command.ExecuteNonQueryAsync();
        await WinUiDatabaseSchema.EnsureAsync(db, default);
        command.CommandText = "SELECT Payload FROM WinUI_SyncBaseline;"; var baseline = await command.ExecuteScalarAsync();
        command.CommandText = "SELECT Value FROM WinUI_FeatureOptions;"; var folder = await command.ExecuteScalarAsync();
        command.CommandText = "SELECT Sha256 FROM WinUI_ContentHashes;"; var hash = await command.ExecuteScalarAsync();
        Check((string?)baseline == "retained payload" && (string?)folder == "retained folder" && (string?)hash == "retained hash",
            "Upgrade leaves obsolete sync data untouched without using or recreating the feature");
        await fixture.Store.SetRatingAsync(fixture.Mod.GameFileId, 3);
        Check((await fixture.Store.LoadAsync())[fixture.Mod.GameFileId].Rating == 3,
            "Personal ratings remain functional after synchronization removal");
    }
}
