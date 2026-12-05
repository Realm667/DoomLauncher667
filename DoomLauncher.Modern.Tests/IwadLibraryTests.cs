using System.IO.Compression;
using System.Reflection;
using System.Text;
using DoomLauncher.WinUI.Services;
using Microsoft.Data.Sqlite;

internal static class IwadLibraryTests
{
    public static async Task VerifyAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "DL667-iwad-versions-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var database = Path.Combine(root, "DoomLauncher.sqlite");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), database);
            var locator = new Locator(database);
            var library = new SqliteNativeLibraryService(locator);
            await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();
            var first = MakeArchive("one", 1);
            var second = MakeArchive("two", 2);
            var imported = await library.ImportAsync(first);
            Require(!(await library.LoadGameAsync(imported.GameFileId)).IsIwad,
                "A mod keeps its editable base IWAD.");
            await library.SaveIwadAsync(new(null, "Test Doom", imported.FileName, "DOOM.WAD", "1.6"));
            Require((await library.LoadGameAsync(imported.GameFileId)).IsIwad,
                "An IWAD entry must be identified independently of a saved base IWAD.");
            var entry = (await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync()).Entries.Single();
            Require(typeof(LibraryCatalogEntry).GetProperty("Version")?.GetValue(entry) as string == "1.6",
                "IWAD library rows must expose the stored version, independently of the selected base IWAD.");

            Require(entry.Author == "—", "An unknown author must be shown as a dash, never as the archive filename.");
            Require(entry.ReleaseDateAt is null, "An unknown IWAD has no checksum-derived release date.");
            // Metadata fixture only: the synthetic payload is not a real Doom checksum match.
            var authorDefinition = (await library.LoadLauncherDefinitionsAsync()).Iwads.Single();
            var knownAuthor = authorDefinition with { Md5 = "1cd63c5ddff1bf8ce844237f580e9cf3", FileSize = 11159840 };
            await using (var authors = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
            {
                await authors.OpenAsync();
                async Task Execute(string sql)
                { await using var command = authors.CreateCommand(); command.CommandText = sql; await command.ExecuteNonQueryAsync(); }
                async Task<string> DisplayAuthor() => (await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync()).Entries.Single().Author;
                await library.SaveIwadAsync(knownAuthor);
                Require(await DisplayAuthor() == "id Software", "Known IWAD credits must be populated from the checksum catalog.");
                await Execute("UPDATE GameFiles SET Author=NULL;");
                Require(await DisplayAuthor() == "id Software", "Existing blank IWAD authors must project verified catalog credits without archive reads.");
                await Execute("INSERT INTO WinUI_MetadataLocks(GameFileID,Field) SELECT GameFileID,'Author' FROM GameFiles;");
                await library.SaveIwadAsync(knownAuthor);
                Require(await DisplayAuthor() == "—", "An explicitly locked blank author must stay blank in storage and display.");
                await Execute("DELETE FROM WinUI_MetadataLocks; UPDATE GameFiles SET Author='My credit';");
                await library.SaveIwadAsync(knownAuthor);
                Require(await DisplayAuthor() == "My credit", "User authors must survive verified IWAD metadata updates.");
                await Execute("UPDATE GameFiles SET Author=NULL;");
                await library.SaveIwadAsync(authorDefinition);
                Require(await DisplayAuthor() == "—", "Structural IWAD recognition must not invent authors.");

                var knownRelease = authorDefinition with { Md5 = "90facab21eede7981be10790e3f82da2", FileSize = 4207819 };
                var catalog = new SqliteLibraryCatalog(locator, new UiLocalization());
                async Task<LibraryCatalogEntry> ReadEntry() => (await catalog.LoadAsync()).Entries.Single();
                await Execute("UPDATE GameFiles SET ReleaseDate=NULL, Map=NULL, MapCount=0;");
                await library.SaveIwadAsync(knownRelease);
                await using (var storedMetadata = authors.CreateCommand())
                {
                    storedMetadata.CommandText = "SELECT COUNT(*) FROM GameFiles WHERE ReleaseDate='1993-12-10' AND MapCount=9;";
                    Require((long?)await storedMetadata.ExecuteScalarAsync() == 1,
                        "Saving an identified IWAD fills missing release and map metadata in the database.");
                }
                var saved = await ReadEntry();
                Require(saved.ReleaseDateAt == new DateTime(1993, 12, 10) && saved.MapCount == 9,
                    "A confirmed IWAD must expose typed release and map metadata.");
                await Execute("UPDATE GameFiles SET ReleaseDate=NULL, MapCount=0;");
                var projected = await ReadEntry();
                Require(projected.ReleaseDateAt == saved.ReleaseDateAt && projected.ReleaseDate == saved.ReleaseDate
                    && projected.MapCount == saved.MapCount && projected.Maps == "9",
                    "An existing IWAD with missing metadata must use the same checksum-backed values.");
                await Execute("INSERT INTO WinUI_MetadataLocks(GameFileID,Field) SELECT GameFileID,'ReleaseDate' FROM GameFiles;"
                    + " INSERT INTO WinUI_MetadataLocks(GameFileID,Field) SELECT GameFileID,'Maps' FROM GameFiles;");
                await library.SaveIwadAsync(knownRelease);
                var locked = await ReadEntry();
                Require(locked.ReleaseDateAt is null && locked.MapCount == 0,
                    "Explicitly locked blank fields must stay blank in storage and display.");
                await Execute("DELETE FROM WinUI_MetadataLocks; UPDATE GameFiles SET ReleaseDate='2000-01-01', Map='MAP42', MapCount=1;");
                await library.SaveIwadAsync(knownRelease);
                var customMetadata = await ReadEntry();
                Require(customMetadata.ReleaseDateAt == new DateTime(2000, 1, 1) && customMetadata.MapCount == 1,
                    "Stored release and map metadata must take precedence over the checksum catalog.");
                await Execute("UPDATE GameFiles SET MapCount=0;");
                await library.SaveIwadAsync(knownRelease);
                Require((await ReadEntry()).Maps == "MAP42", "A legacy map list without a saved count takes precedence over the catalog.");
                await Execute("UPDATE GameFiles SET ReleaseDate=NULL, Map=NULL, MapCount=0;");
                await library.SaveIwadAsync(knownRelease with { FileSize = 10 });
                var mismatched = await ReadEntry();
                Require(mismatched.ReleaseDateAt is null && mismatched.MapCount == 0,
                    "A mismatched checksum record must not supply release and map metadata.");
            }
            await IwadVersionDetector.EnsureLoadedAsync();
            var registeredGrouping = IwadVersionDetector.StoredGrouping("54978d12de87f162b9bcc011676cb3c0", "");
            var latestGrouping = IwadVersionDetector.StoredGrouping("1cd63c5ddff1bf8ce844237f580e9cf3", "");
            Require(registeredGrouping.Key == "Doom Registered" && latestGrouping.Order > registeredGrouping.Order,
                "Doom 1.666 must precede 1.9 according to the curated chronology, not ordinary version parsing.");
            Require(IwadVersionDetector.StoredGrouping("unknown", "").Key == "", "Unknown contents must never group by title or filename.");
            var groupInput = new[] {
                entry with { GameFileId=10, Title="Renamed old Doom", Version="1.666", VersionGroup=registeredGrouping.Key, ReleaseOrder=registeredGrouping.Order },
                entry with { GameFileId=11, Title="My Doom", Version="1.9", VersionGroup=latestGrouping.Key, ReleaseOrder=latestGrouping.Order },
                entry with { GameFileId=12, Edition="The Ultimate Doom", VersionGroup="The Ultimate Doom", ReleaseOrder=1 },
                entry with { GameFileId=13, Title="My Doom", VersionGroup="", ReleaseOrder=null },
                entry with { GameFileId=14, Category="Mod", VersionGroup=latestGrouping.Key, ReleaseOrder=100 }
            };
            var groups = IwadVersionGroups.Build(groupInput);
            Require(groups.Count == 1 && groups["Doom Registered"].Select(e => e.GameFileId).SequenceEqual(new[] {11,10}),
                "Group exact verified editions, preserve IDs/custom titles and exclude Ultimate, unknown contents and Mods.");
            var numbered = new[] {
                entry with { GameFileId=20, VersionGroup="Doom II", Version="1.9", ReleaseOrder=5 },
                entry with { GameFileId=21, VersionGroup="Doom II", Version="1.666", GroupVersionLabel="1.666 (German)" },
                entry with { GameFileId=22, VersionGroup="Doom II", Version="1.7a", ReleaseOrder=3 },
                entry with { GameFileId=23, VersionGroup="Doom II", Version="", GroupVersionLabel="Xbox" }
            };
            Require(IwadVersionGroups.Build(numbered)["Doom II"].Select(e => e.GameFileId).SequenceEqual(new[] {20,22,21,23}),
                "Numbered editions sort above undated releases, including unranked variants and decimal-style Doom versions.");
            Require(IwadVersionDetector.IdentitySuffix("Doom II: Hell on Earth", "Doom II", "1.9") == "1.9"
                && IwadVersionDetector.IdentitySuffix("Final Doom: The Plutonia Experiment", "Final Doom: Plutonia", "1.9") == "1.9"
                && IwadVersionDetector.IdentitySuffix("My Doom", "Doom II", "1.9") == "Doom II 1.9",
                "Canonical title aliases suppress redundant edition text while custom names retain it.");
            Require(IwadVersionDetector.IdentitySuffix("Strife: Teaser (Old Version)", "Strife: Teaser (Old Version)", "1.0") == "Teaser 1.0"
                && IwadVersionDetector.IdentitySuffix("Hexen: Deathkings of the Dark Citadel", "Hexen: Deathkings", "1.1") == "1.1"
                && IwadVersionDetector.IdentitySuffix("Heretic (Registered)", "Heretic", "1.0") == "1.0",
                "Known edition aliases and qualifiers retain concise version labels.");
            Require(IwadVersionDetector.IsBase("hexen.wad", "abb033caf81e26f12a2103e1fa25453f", "", "Hexen: Beyond Heretic")
                && !IwadVersionDetector.IsBase("hexen.wad", "b68140a796f6fd7f3a5d3226a32b93be", "", "Hexen: Beyond Heretic"),
                "Deathkings requires a registered retail Hexen IWAD.");
            await VerifyPackagedTitlePicAsync(root);
            await VerifyGroupingCatalogAsync();
            var custom = new IwadGroupingOverride("My Doom versions", "Custom description");
            var manuallyGrouped = IwadVersionGroups.ApplyOverride(groupInput[0], custom);
            Require(manuallyGrouped.VersionGroup == custom.Group && manuallyGrouped.GroupVersionLabel == custom.VersionLabel
                && manuallyGrouped.Title == groupInput[0].Title && manuallyGrouped.Version == "1.666" && manuallyGrouped.ReleaseOrder is null,
                "Moving an IWAD changes only presentation and discards chronology from the old group.");
            Require(IwadVersionGroups.ApplyOverride(groupInput[1], new("")).VersionGroup.Length == 0,
                "An explicit standalone override removes the catalog grouping.");
            Require(IwadVersionGroups.Build([manuallyGrouped, groupInput[3] with { VersionGroup = "my doom versions" }]).Count == 1,
                "Equivalent custom group names and unranked variants share one group.");
            var statePath=Path.Combine(root,"group-state.json");
            var previousState=Environment.GetEnvironmentVariable(JsonUserLibraryStateStore.StateEnvironmentVariable);
            try
            {
                Environment.SetEnvironmentVariable(JsonUserLibraryStateStore.StateEnvironmentVariable,statePath);
                var stateStore=new JsonUserLibraryStateStore();
                await stateStore.SaveAsync(UserLibraryState.Empty with {GroupIwadVersions=false, ExpandedIwadVersionGroups=new HashSet<string>{"Doom Registered"},
                    IwadGroupingOverrides = new Dictionary<int, IwadGroupingOverride> { [10] = custom, [11] = new("") }});
                var restored=await stateStore.LoadAsync();
                Require(!restored.GroupIwadVersions && restored.ExpandedIwadVersionGroups!.SetEquals(new[]{"Doom Registered"})
                    && restored.IwadGroupingOverrides![10] == custom && restored.IwadGroupingOverrides[11].Group == "",
                    "Grouping preference and expansion keys must survive a portable state roundtrip.");
            }
            finally {Environment.SetEnvironmentVariable(JsonUserLibraryStateStore.StateEnvironmentVariable,previousState);}
            var method = typeof(SqliteNativeLibraryService).GetMethod("ImportIwadAsync", [typeof(string), typeof(CancellationToken)]);
            Require(method is not null, "An IWAD import must preserve separate versions rather than overwrite an archive with the same source name.");
            async Task<NativeImportResult> Import(string path, CancellationToken token = default) =>
                await (Task<NativeImportResult>)method!.Invoke(library, [path, token])!;
            // The existing identical manual definition is reused without adding a Mod row.
            var definitions = await library.LoadLauncherDefinitionsAsync();
            var detected = await library.DetectIwadVersionAsync(first, "DOOM.WAD");
            await library.SaveIwadAsync(definitions.Iwads.Single() with { Md5 = detected.Md5, FileSize = detected.FileSize });
            var duplicate = await Import(first);
            Require(duplicate.WasSkipped && duplicate.GameFileId == imported.GameFileId, "Duplicate IWAD contents must reuse the original definition.");
            var different = await Import(second);
            Require(different.GameFileId != imported.GameFileId && different.FileName.StartsWith("GameWads\\", StringComparison.OrdinalIgnoreCase), "Another IWAD version needs a separate managed archive and library ID.");
            var bytesBefore = await File.ReadAllBytesAsync(different.DestinationPath);
            var duplicateSecond = await Import(second);
            var bytesAfter = await File.ReadAllBytesAsync(different.DestinationPath);
            Require(duplicateSecond.WasSkipped && bytesBefore.SequenceEqual(bytesAfter), "Repeated IWAD imports must preserve the existing ZIP.");
            Require((await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync()).Entries.Count == 2, "Deduplication must not leave unprotected Mod rows.");
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            try { await Import(first, cancellation.Token); throw new InvalidOperationException("Cancelled IWAD import succeeded."); }
            catch (OperationCanceledException) { }

            var multiple = Path.Combine(root, "multiple.zip");
            using (var zip = ZipFile.Open(multiple, ZipArchiveMode.Create))
                foreach (var part in new[] { ("first/DOOM.WAD", (byte)3), ("second/DOOM.WAD", (byte)4) })
                    using (var stream = zip.CreateEntry(part.Item1).Open()) stream.Write(Wad(part.Item2));
            try { await Import(multiple); throw new InvalidOperationException("Ambiguous multi-IWAD ZIP was imported."); }
            catch (InvalidDataException) { }
            Require((await library.LoadLauncherDefinitionsAsync()).Iwads.Count == 2, "A rejected ambiguous archive must not change the library.");
            var disguised = Path.Combine(root, "same-name-patch.zip");
            using (var zip = ZipFile.Open(disguised, ZipArchiveMode.Create))
            {
                var patch = Wad(5); patch[0] = (byte)'P';
                using (var stream = zip.CreateEntry("first/DOOM.WAD").Open()) stream.Write(patch);
                using (var stream = zip.CreateEntry("second/DOOM.WAD").Open()) stream.Write(Wad(6));
            }
            try { await Import(disguised); throw new Exception("Ambiguous patch and base with the same internal filename were imported."); }
            catch (InvalidDataException) { }
            var third = MakeArchive("three", 3);
            var concurrent = await Task.WhenAll(Import(third), Import(third));
            Require(concurrent.Count(item => item.WasSkipped) == 1 && concurrent[0].GameFileId == concurrent[1].GameFileId,
                "Concurrent imports of the same IWAD must produce only one protected library entry.");
            var deathkings = Path.Combine(root, "deathkings.zip");
            using (var zip = ZipFile.Open(deathkings, ZipArchiveMode.Create))
                using (var stream = zip.CreateEntry("HEXDD.WAD").Open()) stream.Write(Wad(9));
            try { await Import(deathkings); throw new Exception("Deathkings without Hexen was imported."); }
            catch (InvalidOperationException) { }
            Require((await library.LoadLauncherDefinitionsAsync()).Iwads.Count == 3
                && (await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync()).Entries.Count == 3
                && Directory.GetFiles(Path.Combine(root, "Data", "GameWads")).Length == 2,
                "Failure after staging and DB insertion must roll back both database rows and the new ZIP.");
            File.Copy(different.DestinationPath, Path.Combine(root, "Data", "GameWads", "same-content-copy.zip"));
            await new FirstSetupService(locator, library).ScanIwadsAsync();
            Require((await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync()).Entries.Count == 3,
                "An IWAD rescan must not create an unprotected Mod row for an identical ZIP copy.");
            File.Copy(multiple, Path.Combine(root, "Data", "GameWads", "ambiguous.zip"));
            File.Copy(disguised, Path.Combine(root, "Data", "GameWads", "ambiguous-patch.zip"));
            var ambiguousScan = await new FirstSetupService(locator, library).ScanIwadsAsync();
            Require(ambiguousScan.Warnings.Count == 2 && (await library.LoadLauncherDefinitionsAsync()).Iwads.Count == 3
                && (await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync()).Entries.Count == 3,
                "The setup scanner must reject ambiguous internal WAD names without replacing definitions or creating unsafe entries.");
            await VerifyEarlyAlphaTitlePicturesAsync(root);
            Console.WriteLine("PASS IWAD version groups and overrides, Alpha title graphics, separate archive names, deduplication and rollback");

            string MakeArchive(string folder, byte value)
            {
                var directory = Path.Combine(root, "input", folder); Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "doom.zip");
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                using var output = zip.CreateEntry("DOOM.WAD").Open(); output.Write(Wad(value)); return path;
            }
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    private static async Task VerifyGroupingCatalogAsync()
    {
        using var catalog = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Assets", "iwad-hashes.json")));
        var expectedLabels = new Dictionary<string, string>
        {
            ["Doom II (German)"] = "1.666 (German)",
            ["Doom II (French)"] = "1.8 (French)",
            ["Doom II BFG Edition"] = "BFG Edition",
            ["Doom II PlayStation Network (Europe)"] = "PS Network (Europe)",
            ["Doom II PlayStation Network (USA)"] = "PS Network (USA)",
            ["Doom II Xbox"] = "Xbox",
            ["Doom II Xbox Live Arcade"] = "Xbox Live Arcade",
            ["Doom II Xbox 360 BFG Edition"] = "Xbox 360 BFG Edition",
            ["Doom II Tapwave Zodiac"] = "v1.2 (Tapwave Zodiac)"
        };
        foreach (var entry in catalog.RootElement.EnumerateArray())
        {
            string Value(string property) => entry.GetProperty(property).GetString()!;
            var edition = Value("edition");
            var version = Value("version");
            var md5 = Value("md5");
            var label = md5.Length == 0 ? "IWAD-ID:" + System.Text.Json.JsonSerializer.Serialize(new
            {
                Edition = edition, Source = Value("label"), Required = ""
            }) : "";
            var placement = IwadVersionDetector.StoredGrouping(md5.Length == 0 ? "stored-md5" : md5, label, version);
            if (expectedLabels.TryGetValue(edition, out var expected))
                Require(placement == ("Doom II", null, expected), $"Unexpected grouping for {edition}.");
            if (md5 == "3cb02349b3df649c86290907eed64e7b")
                Require(edition == "Doom II (French)" && version == "1.8",
                    "The official French Doom II payload must not be identified as a Heretic beta.");
            if (edition == "Doom II Unity")
                Require(placement == ("Doom II", null, $"v{version} (Unity)"), "Unity revisions use separate display labels.");
            if (edition == "Doom Shareware" && version.EndsWith("Beta", StringComparison.Ordinal))
                Require(placement.Key == "Doom Shareware" && placement.Order is > 3 and < 7, "Shareware betas must sort in chronological order.");
            if (md5 == "90facab21eede7981be10790e3f82da2")
                Require(placement == ("Doom Shareware", null, "") && version == "1.0",
                    "The IWAD from id Software's original DOOM1_0.ZIP belongs to the Doom Shareware group as version 1.0.");
            if (edition is "Hacx: Twitch’n Kill" or "Hacx 2.0")
                Require(placement.Key == "Hacx" && placement.Order == (version == "1.2" ? 1 : 2),
                    "Both Hacx versions belong to one group with 2.0-r61 as the representative.");
            if (edition is "Hexen Demo" or "Hexen Mac" or "Hexen Beta")
                Require(placement.Key == "Hexen" && placement.Order is null,
                    "Hexen demo, beta and Mac variants belong to Hexen without replacing the ranked main releases.");
            if (edition is "Hexen - Beyond Heretic (Beta) Shareware" or "Hexen - Beyond Heretic (Mac Edition) Shareware")
                Require(placement.Key.Length == 0, "Hexen Shareware remains a standalone library entry.");
            if (edition is "Doom (PocketPC)" or "The Ultimate Doom Pocket PC")
                Require(placement == ("The Ultimate Doom", null, "Pocket PC"),
                    "Pocket PC versions are variants of The Ultimate Doom.");
            if (edition == "Heretic Wide Area Beta")
                Require(placement.Key == "Heretic" && placement.Order is null,
                    "Wide Area Betas belong to Heretic without replacing a main release.");
            if (edition is "Strife: Teaser (Old Version)" or "Strife: Teaser (New Version)")
                Require(placement.Key == "Strife: Quest for the Sigil" && placement.Order is null,
                    "Strife teasers belong to the main edition without replacing a main release.");
            foreach (var (prefix, group) in new[]
            {
                ("Final Doom: Plutonia", "Final Doom: The Plutonia Experiment"),
                ("Final Doom: TNT Evilution", "Final Doom: TNT Evilution"),
                ("Strife - Veteran Edition", "Strife: Veteran Edition"),
                ("The Ultimate Doom", "The Ultimate Doom")
            })
                if (edition.StartsWith(prefix, StringComparison.Ordinal))
                    Require(placement.Key == group, $"Unexpected grouping for {edition}.");
        }
    }

    private static async Task VerifyPackagedTitlePicAsync(string root)
    {
        var package = Path.Combine(root, "square1.pk3");
        using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
        using (var entry = archive.CreateEntry("graphics/TITLEPIC.png").Open())
        using (var image = new System.Drawing.Bitmap(16, 12))
        {
            image.SetPixel(1, 1, System.Drawing.Color.Red);
            image.Save(entry, System.Drawing.Imaging.ImageFormat.Png);
        }
        var wrapper = Path.Combine(root, "square-iwad.zip");
        using (var zip = ZipFile.Open(wrapper, ZipArchiveMode.Create))
            zip.CreateEntryFromFile(package, "SQUARE1.PK3");
        var bytes = await TitlePicExtractor.TryExtractPngAsync(wrapper, "square1.pk3", default);
        Require(bytes is not null && await TitlePicExtractor.TryExtractPngAsync(wrapper, "other.pk3", default) is null,
            "An IWAD imports the TITLEPIC from its selected PK3 payload regardless of case.");

        var ipk3 = Path.Combine(root, "chex3gzd-rc5.ipk3");
        File.Copy(package, ipk3);
        var distribution = Path.Combine(root, "chex-iwad.zip");
        using (var zip = ZipFile.Open(distribution, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(ipk3, "game/CHEX3GZD-RC5.IPK3");
            using var readme = new StreamWriter(zip.CreateEntry("README.txt").Open());
            readme.Write("Synthetic standalone game distribution");
        }
        var looseArt = await TitlePicExtractor.TryExtractPngAsync(ipk3, "chex3gzd-rc5.ipk3", default);
        var wrappedArt = await TitlePicExtractor.TryExtractPngAsync(distribution, "chex3gzd-rc5.ipk3", default);
        Require(looseArt is not null && wrappedArt is not null && looseArt.SequenceEqual(wrappedArt)
            && await TitlePicExtractor.TryExtractPngAsync(distribution, "unrelated.ipk3", default) is null,
            "An IWAD imports its TITLEPIC from loose IPK3 files and the selected member of a distribution ZIP with companion files.");
        using (var zip = ZipFile.Open(ipk3, ZipArchiveMode.Update))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("zmapinfo.txt").Open()))
                writer.Write("gameinfo { titlepage = \"CUSTOM\" }");
            using var image = new System.Drawing.Bitmap(23, 11);
            using var entry = zip.CreateEntry("graphics/custom.png").Open();
            image.Save(entry, System.Drawing.Imaging.ImageFormat.Png);
        }
        using (var zip = ZipFile.Open(distribution, ZipArchiveMode.Update))
        {
            zip.GetEntry("game/CHEX3GZD-RC5.IPK3")!.Delete();
            zip.CreateEntryFromFile(ipk3, "game/CHEX3GZD-RC5.IPK3");
        }
        var declared = await TitlePicExtractor.TryExtractPngAsync(distribution, default);
        Require(declared is not null, "A ZIP with a readme resolves the titlepage in its game package.");
        using var buffer = new MemoryStream(declared!);
        using var decoded = new System.Drawing.Bitmap(buffer);
        Require(decoded.Width == 23 && decoded.Height == 11, "The configured image takes precedence over TITLEPIC.");
    }

    private static async Task VerifyEarlyAlphaTitlePicturesAsync(string root)
    {
        foreach (var (planar, lumpName) in new[] { (false, "TITLEPIC"), (true, "TITLEPIC"), (false, "DMENUPIC"),
            (false, "QDOOMPIC"), (false, "UACINVT") })
        {
            var header = planar ? 4 : 8;
            var title = new byte[64000 + header];
            BitConverter.GetBytes((short)(planar ? 80 : 320)).CopyTo(title, 0);
            BitConverter.GetBytes((short)200).CopyTo(title, 2);
            var titlePalette = new byte[768];
            for (var x = 0; x < 4; x++)
            {
                title[header + (planar ? x * 16000 : x)] = (byte)(x + 1);
                titlePalette[(x + 1) * 3] = (byte)(64 + x);
            }
            var path = Path.Combine(root, $"title-{planar}-{lumpName}.wad");
            var lumps = new List<(string, byte[])> { (lumpName, title), ("PLAYPAL", new byte[768]), ("TITLEPAL", titlePalette) };
            if (lumpName is "QDOOMPIC" or "UACINVT")
            {
                lumps.Add(("TITLEPIC", new byte[64000]));
                lumps.Add(lumpName == "QDOOMPIC"
                    ? ("DDFGAME", Encoding.ASCII.GetBytes("[EDGE]\n// TITLE_GRAPHIC=TITLEPIC;\ntitle_graphic=\"QDOOMPIC\";"))
                    : ("ZMAPINFO", Encoding.ASCII.GetBytes("map MAP01 { titlepage=\"TITLEPIC\" }\ngameinfo { /* titlepage=TITLEPIC */ TITLEPAGE=\"UACINVT\" }")));
            }
            var directory = 12 + lumps.Sum(lump => lump.Item2.Length);
            using (var writer = new BinaryWriter(File.Create(path)))
            {
                writer.Write("IWAD"u8);
                writer.Write(lumps.Count);
                writer.Write(directory);
                foreach (var (_, bytes) in lumps) writer.Write(bytes);
                var position = 12;
                foreach (var (name, bytes) in lumps)
                {
                    writer.Write(position);
                    writer.Write(bytes.Length);
                    writer.Write(Encoding.ASCII.GetBytes(name.PadRight(8, '\0')));
                    position += bytes.Length;
                }
            }
            var png = await TitlePicExtractor.TryExtractPngAsync(path, default);
            Require(png is not null, "A WAD title graphic must decode whether stored as TITLEPIC or only as DMENUPIC.");
            using var stream = new MemoryStream(png!);
            using var bitmap = new System.Drawing.Bitmap(stream);
            Require(bitmap.Width == 320 && bitmap.Height == 200
                && Enumerable.Range(0, 4).All(x => bitmap.GetPixel(x, 0).R == 64 + x),
                "Alpha TITLEPIC must use TITLEPAL and restore the original pixel order.");
        }
    }

    private static byte[] Wad(byte value)
    {
        using var memory = new MemoryStream(); using var writer = new BinaryWriter(memory);
        writer.Write(Encoding.ASCII.GetBytes("IWAD")); writer.Write(1); writer.Write(13);
        writer.Write(value); writer.Write(12); writer.Write(1); writer.Write(Encoding.ASCII.GetBytes("TESTDATA"));
        return memory.ToArray();
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private sealed class Locator(string database) : IDoomLauncherDatabaseLocator { public string FindDatabase() => database; }
}
