using System.IO.Compression;
using System.Text;
using DoomLauncher.WinUI.Services;

internal static class IwadIdentityTests
{
    internal static async Task VerifyModScanAsync(string sources, string fixture)
    {
        var files = Directory.GetFiles(sources, "*.zip");
        Require(files.Length > 0 && !Directory.Exists(fixture), "The mod-scan fixture requires existing inputs and a new destination.");
        Directory.CreateDirectory(fixture);
        var db = Path.Combine(fixture, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), db);
        var locator = new Locator(db);
        var library = new SqliteNativeLibraryService(locator);
        var setup = new FirstSetupService(locator, library);
        await setup.EnsureManagedLayoutAsync();
        var mods = Path.Combine(fixture, (await library.LoadSettingsAsync()).GameFileDirectory, "Mods");
        foreach (var file in files) File.Copy(file, Path.Combine(mods, Path.GetFileName(file)));

        var control = Path.Combine(mods, "known-base.zip");
        using (var zip = ZipFile.Open(control, ZipArchiveMode.Create))
        using (var wad = zip.CreateEntry("doom2.wad").Open())
        {
            var bytes = Wad("MAP01", "MAP33", "CWILV32"); bytes[0] = (byte)'I';
            wad.Write(bytes);
        }
        var inspection = await setup.InspectModsForIwadsAsync(default);
        Require(inspection.Prompts.Count == 1 && inspection.Prompts[0].FileName == "known-base.zip"
            && inspection.UnreadableArchives.Count == 0, "Only the genuine IWAD control should show a prompt: "
            + string.Join(", ", inspection.Prompts.Select(prompt => $"{prompt.FileName}: {string.Join(", ", prompt.DetectedIwads)}")));
        File.Delete(control);
        await setup.ScanModsAsync(default, null, new(new Dictionary<string, IwadInModsAction>(), inspection.UnreadableArchives));
        var catalog = await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync();
        Require(catalog.Entries.Count == files.Length && catalog.Entries.All(entry => entry.Category == "Mod")
            && files.All(file => File.Exists(Path.Combine(mods, Path.GetFileName(file)))), "The complete scan must retain each archive as a Mod.");
        foreach (var name in files.Select(Path.GetFileName).Order()) Console.WriteLine("PASS Mod without IWAD prompt: " + name);
        Console.WriteLine("PASS The genuine IWAD control is detected during the same scan.");
    }

    public static async Task VerifyAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "DL667-identities-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await VerifyRegisteredModArchiveAsync(Path.Combine(root, "registered-mod"));
            Require(!MapTrackingService.IsUnsupportedLogProtocol("UZDoom", "5.0.0-rc.1")
                && MapTrackingService.IsUnsupportedLogProtocol("UZDoom", "5.0.3")
                && MapTrackingService.IsUnsupportedLogProtocol("UZDoom", "5.1.0")
                && !MapTrackingService.IsUnsupportedLogProtocol("GZDoom", "4.14.2"), "Unvalidated UZDoom log protocols must not enable automatic progress.");
            await IwadVersionDetector.EnsureLoadedAsync();
            using var hashes = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "iwad-hashes.json")));
            using var versionNotes = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "iwad-version-notes.json")));
            var exact = hashes.RootElement.EnumerateArray().Where(entry => !string.IsNullOrEmpty(entry.GetProperty("md5").GetString()))
                .ToDictionary(entry => (entry.GetProperty("md5").GetString(), entry.GetProperty("size").GetInt64()));
            foreach (var note in versionNotes.RootElement.EnumerateArray())
            {
                var key = (note.GetProperty("md5").GetString(), note.GetProperty("size").GetInt64());
                Require(exact.TryGetValue(key, out var releaseEntry)
                    && releaseEntry.GetProperty("sha1").GetString() == note.GetProperty("sha1").GetString()
                    && !string.IsNullOrWhiteSpace(releaseEntry.GetProperty("version").GetString())
                    && releaseEntry.TryGetProperty("releaseDate", out var date)
                    && PublicationDate.ParseIso(date.GetString()).HasValue
                    && !string.IsNullOrWhiteSpace(note.GetProperty("de").GetString())
                    && !string.IsNullOrWhiteSpace(note.GetProperty("en").GetString()),
                    $"Each IWAD with version notes must retain the exact fingerprint, version and a displayable date: {key.Item1}.");
            }
            var legacyMd5 = new[] { "54978d12de87f162b9bcc011676cb3c0", "11e1cd216801ea2657723abc86ecb01f", "740901119ba2953e3c7f3764eca6e128", "dae9b1eea1a8e090fdfa5707187f4a43", "b6afa12a8b22e2726a8ff5bd249223de", "9c877480b8ef33b7074f1f0c07ed6487", "049e32f18d9c9529630366cfc72726ea", "981b03e6d1dc033301aa3095acc437ce", "792fd1fea023d61210857089a7c1e351", "c4fe9fd920207691a9f493668e0a2083", "1cd63c5ddff1bf8ce844237f580e9cf3", "fb35c4a5a9fd49ec29ab6e900572c524", "e4f120eab6fb410a5b6e11c947832357", "0c8758f102ccafe26a3040bee8ba5021", "f0cefca49926d00903cf57551d901abe", "25e1459ca71d321525f84628f45ca8cd", "c3bea40570c23e511a7ed3ebcd9865f7", "4e158d9953c79ccf97bd0663244cc6b6", "75c8cf89566741fa9d22447604053bd7", "023b52175d2f260c3bdc5528df5d0a8c", "ae779722390ec32fa37b0d361f7d82f8", "3117e399cdb4298eaa3941625f4b2923", "1e4cb4ef075ad344dd63971637307e04", "66d686b1ed6d35ff103f15dbd30e0341", "876a5a44c7b68f04b3bb9bc7a5bd69d6", "b2543a03521365261d0a0f74d5dd90f0", "abb033caf81e26f12a2103e1fa25453f", "1077432e2690d390c256ac908b5f4efa", "78d5898e99e220e4de64edaa0e479593", "2fed2031a5b03892106e0f117f17901f", "25485721882b050afa96a56e5758dd52" };
            Require(legacyMd5.All(md5 => hashes.RootElement.EnumerateArray().Any(e => e.GetProperty("md5").GetString() == md5)), "All 31 previously supported content identities must survive catalog expansion.");
            Require(hashes.RootElement.EnumerateArray().Where(e => e.TryGetProperty("sha1",out _)).All(e => System.Text.RegularExpressions.Regex.IsMatch(e.GetProperty("sha1").GetString()!, "^[a-f0-9]{40}$")), "Catalog SHA-1 fingerprints must be well formed.");
            var delaweare = IwadVersionDetector.StoredReleaseMetadata("9691100ff85b0902be3851890ec5aca9", 83219726, "", "1.0.0.0");
            var german = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            Require(delaweare.ReleaseDate?.ToStorage() == "2014-06"
                && delaweare.ReleaseDate?.ToDisplay() == "2014/06"
                && PublicationDate.ParseReadable("Juni 2014", german) == delaweare.ReleaseDate,
                "Exact IWAD detection and localized entry preserve Delaweare's month precision.");
            var registered = IwadVersionDetector.IdentifyHash("", "7742089b4468a736cadb659a7deca3320fe6dcbd", 11159840);
            var ultimate = IwadVersionDetector.IdentifyHash("", "9b07b02ab3c275a6a7570c3f73cc20d63a0e3833", 12408292);
            Require(registered == ("Doom Registered", "1.9") && ultimate == ("The Ultimate Doom", "1.9"), "Identical doom.wad names must retain their exact edition and common 1.9 version.");
            var alias = new NativeIwadDefinition(1, "My Doom", "base.zip", "DOOM.WAD", "1.9", "1cd63c5ddff1bf8ce844237f580e9cf3");
            Require(alias.Name == "My Doom" && alias.DisplayLabel == "My Doom · Doom (Registered) 1.9", "Detected labels must preserve custom aliases while disambiguating the edition.");
            using var identities = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "iwad-identities.json")));
            var rules = identities.RootElement.GetProperty("rules");
            Require(rules.GetArrayLength() == 45 && identities.RootElement.GetProperty("names").EnumerateArray().Any(n => n.GetString() == "square.pk3"), "Both UZDoom's Names and IWad blocks must be represented, including Square's extra alias.");
            foreach (var rule in rules.EnumerateArray())
            {
                var bytes = Wad(rule.GetProperty("mustContain").EnumerateArray().Select(n => n.GetString()!).ToArray()); bytes[0] = (byte)'I';
                var fixture = Path.Combine(root, "rule.wad"); await File.WriteAllBytesAsync(fixture, bytes);
                var candidate = (await IwadVersionDetector.ScanArchiveAsync(fixture, default)).Single();
                Require(candidate.SuggestedName == rule.GetProperty("edition").GetString() && candidate.Version == "", "Ordered UZDoom rule failed: " + rule.GetProperty("edition").GetString());
            }
            var package = Path.Combine(root, "renamed.ipk3");
            using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("SQU-IWAD").Open())) writer.Write("marker");
                using (var writer = new StreamWriter(zip.CreateEntry("maps/E1A1.wad").Open())) writer.Write("map");
            }
            var identified = await IwadVersionDetector.ScanArchiveAsync(package, default);
            Require(identified.Count == 1 && identified[0].SuggestedName == "The Adventures of Square"
                && identified[0].Version == "", "Renamed IPK3 must identify its edition from contents without inventing a version.");
            var renamed = Path.Combine(root, "doom.wad");
            var chexIwad = Wad("E1M1", "CYCLA1", "FLMBA1", "MAPINFO");
            chexIwad[0] = (byte)'I';
            await File.WriteAllBytesAsync(renamed, chexIwad);
            var chex = await IwadVersionDetector.ScanArchiveAsync(renamed, default);
            Require(chex.Count == 1 && chex[0].SuggestedName.Contains("Chex"), "An IWAD header and Chex signature identify a renamed base game.");
            await File.WriteAllBytesAsync(renamed, Wad("MAP01"));
            Require((await IwadVersionDetector.ScanArchiveAsync(renamed, default)).Count == 0,
                "An ordinary MAP01 patch must not become a Doom II IWAD.");
            await File.WriteAllBytesAsync(renamed, Wad("MAP01", "MAP33", "CWILV32", "TITLEPIC"));
            Require((await IwadVersionDetector.ScanArchiveAsync(renamed, default)).Count == 0,
                "A Lunacy-style PWAD with the Xbox bonus-map markers is not a standalone IWAD.");
            foreach (var signature in new[]
            {
                new[] { "MAP01", "MAP33", "CWILV32", "PLAYPAL", "COLORMAP" },
                new[] { "MAP01", "CAMO1", "PLAYPAL", "COLORMAP" },
                new[] { "E1M1", "TITLE", "MUS_E1M1" },
                new[] { "TITLE", "MAP01", "WINNOWR" },
                new[] { "E1M1", "CYCLA1", "FLMBA1", "MAPINFO" },
            })
            {
                await File.WriteAllBytesAsync(renamed, Wad(signature));
                Require((await IwadVersionDetector.ScanArchiveAsync(renamed, default)).Count == 0,
                    "An unverified PWAD remains a patch even with base-game markers: " + string.Join(" ", signature));
            }
            var spritePatch = Wad("LTFCTOP", "S_START", "STFFC0", "S_END");
            spritePatch[0] = (byte)'I';
            await File.WriteAllBytesAsync(renamed, spritePatch);
            Require((await IwadVersionDetector.ScanArchiveAsync(renamed, default, forModScan: true)).Count == 0,
                "A sprite and status bar patch without levels or palettes must remain a mod despite its IWAD header.");
            var legacyMapPatch = Wad("MAP04", "THINGS");
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(legacyMapPatch.AsSpan(12), int.MaxValue);
            await File.WriteAllBytesAsync(renamed, legacyMapPatch);
            Require((await IwadVersionDetector.ScanArchiveAsync(renamed, default, forModScan: true)).Count == 0,
                "A zero-length map marker has no payload offset to validate.");
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(legacyMapPatch.AsSpan(16), 1);
            await File.WriteAllBytesAsync(renamed, legacyMapPatch);
            try
            {
                await IwadVersionDetector.ScanArchiveAsync(renamed, default, forModScan: true);
                throw new InvalidOperationException("Malformed nonempty WAD lump was accepted.");
            }
            catch (InvalidDataException) { }
            await VerifyPackagesWithSevenZipDataAsync(root);
            foreach (var required in new[] { "heretic.wad", "doom.wad" })
            {
                var conversion = Path.Combine(root, required + ".zip");
                using (var zip = ZipFile.Open(conversion, ZipArchiveMode.Create))
                {
                    using (var entry = zip.CreateEntry("doom-payload.wad").Open())
                    {
                        var ultimateRule = rules.EnumerateArray().Single(rule => rule.GetProperty("edition").GetString() == "The Ultimate DOOM");
                        var bytes = Wad(ultimateRule.GetProperty("mustContain").EnumerateArray().Select(name => name.GetString()!).ToArray());
                        bytes[0] = (byte)'I';
                        entry.Write(bytes);
                    }
                    using var payload = new MemoryStream();
                    using (var packageFile = new ZipArchive(payload, ZipArchiveMode.Create, leaveOpen: true))
                    using (var text = new StreamWriter(packageFile.CreateEntry("GAMEINFO.TXT").Open()))
                        text.Write($"IWAD = \"{required}\"\n");
                    using var packageEntryStream = zip.CreateEntry("conversion.pk3").Open();
                    payload.Position = 0;
                    payload.CopyTo(packageEntryStream);
                }
                Require((await IwadVersionDetector.ScanArchiveAsync(conversion, default)).Count == 1,
                    "Conversions continue to expose embedded IWAD data to explicitly requested IWAD scans and metadata protection.");
                Require((await IwadVersionDetector.ScanArchiveAsync(conversion, default, forModScan: true)).Count == (required == "doom.wad" ? 1 : 0),
                    "Only a conflicting base declaration keeps the detected IWAD from triggering a mod-scan relocation prompt.");
            }
            var database = Path.Combine(root, "DoomLauncher.sqlite");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), database);
            var locator = new Locator(database); var library = new SqliteNativeLibraryService(locator);
            await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();
            var bundle = Path.Combine(root, "square-with-companion.zip");
            using (var zip = ZipFile.Open(bundle, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(package, "renamed.ipk3");
                using var companion = zip.CreateEntry("bonus.wad").Open();
                companion.Write(Wad("MAP99", "THINGS"));
            }
            var importedPackage = await library.ImportIwadAsync(bundle);
            var packageEntry = (await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync()).Entries.Single();
            var packageDetails = await library.LoadGameAsync(importedPackage.GameFileId);
            Require(packageEntry.MapCount == 1 && packageEntry.ReleaseDateAt is null
                && packageDetails.Author == "BigBrik Games" && packageDetails.Description.Contains("Circle of Evil"),
                "A recognized IPK3 imports source-backed credits and counts only its own maps, with no unverified release date.");
            var catalog = new SqliteLibraryCatalog(locator, new UiLocalization());
            var basisEntries = hashes.RootElement.EnumerateArray().Where(entry => entry.TryGetProperty("baseVersion", out _)).ToArray();
            Require(basisEntries.Length == 17 && basisEntries.All(entry => Version.TryParse(entry.GetProperty("version").GetString(), out _)),
                "Each of the 17 ports and prereleases with a base version must have a numeric version field.");
            var bfgHash = "fb35c4a5a9fd49ec29ab6e900572c524";
            var bfg = new NativeIwadDefinition(2, "Doom 3 BFG Edition", "bfg.zip", "DOOM.WAD",
                IwadVersionDetector.StoredVersion(bfgHash, ""), bfgHash);
            Require(bfg.Version == "1.9" && bfg.DisplayLabel.EndsWith("Base 1.9ud")
                && IwadVersionDetector.DisplayVersion("Heretic Wide Area Beta", "1.0", "1.0") == "Beta · Base 1.0",
                "A base version must supplement the port or beta label.");
            var port = packageEntry with { GameFileId = -1, VersionGroup = "The Ultimate Doom", GroupVersionLabel = "Xbox",
                Edition = "The Ultimate Doom Xbox", Version = "1.9", BaseVersion = "1.9ud" };
            var release = port with { GameFileId = -2, Edition = "The Ultimate Doom KEX", GroupVersionLabel = "", Version = "1.1", BaseVersion = "" };
            Require(IwadVersionGroups.Build([port, release])["The Ultimate Doom"][0] == release,
                "A port's base version must not change the chronological release grouping.");
            const string noteHash = "c4fe9fd920207691a9f493668e0a2083";
            const long noteSize = 12408292;
            Require(IwadVersionDetector.StoredVersionNotes(noteHash.ToUpperInvariant(), noteSize, "de-DE")
                    .Contains("Thy Flesh Consumed")
                && IwadVersionDetector.StoredVersionNotes(noteHash, noteSize + 1, "en-US") == ""
                && IwadVersionDetector.StoredVersionNotes("00000000000000000000000000000000", noteSize, "en-US") == "",
                "IWAD notes require both the exact hash and file size.");
            await using (var noteConnection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database};Pooling=False"))
            {
                await noteConnection.OpenAsync();
                await using var noteCommand = noteConnection.CreateCommand();
                noteCommand.CommandText = "UPDATE WinUI_IwadMetadata SET Md5=$hash, FileSize=$size;";
                noteCommand.Parameters.AddWithValue("$hash", noteHash);
                noteCommand.Parameters.AddWithValue("$size", noteSize);
                Require(await noteCommand.ExecuteNonQueryAsync() == 1, "Expected the single imported IWAD fixture.");
                var englishDetails = (await catalog.LoadAsync()).Entries.Single().Description;
                var localized = new UiLocalization();
                localized.SetLanguage("de-DE");
                var germanDetails = (await new SqliteLibraryCatalog(locator, localized).LoadAsync()).Entries.Single().Description;
                localized.SetLanguage("en-US");
                Require(englishDetails.StartsWith("Version differences\n") && germanDetails.StartsWith("Versionsunterschiede\n")
                    && englishDetails.EndsWith(packageDetails.Description) && germanDetails.EndsWith(packageDetails.Description),
                    "Library descriptions prepend localized version notes and preserve the original description.");
                noteCommand.Parameters["$hash"].Value = identified[0].Md5;
                noteCommand.Parameters["$size"].Value = identified[0].FileSize;
                await noteCommand.ExecuteNonQueryAsync();
            }
            foreach (var (input, stored, display) in new[]
            {
                ("2014", "2014", "2014"),
                ("2014-06", "2014-06", "2014/06"),
                ("2014/06", "2014-06", "2014/06"),
                ("2014-06-05", "2014-06-05", "2014/06/05"),
                ("1995/02/07", "1995-02-07", "1995/02/07"),
                ("", "", "—"),
            })
            {
                await library.UpdateGameAsync(packageDetails with { ReleaseDate = input });
                Require((await library.LoadGameAsync(importedPackage.GameFileId)).ReleaseDate == stored
                    && (await catalog.LoadAsync()).Entries.Single().ReleaseDate == display,
                    "Editing an IWAD preserves the date precision through storage and display.");
            }
            using (var wrapper = ZipFile.OpenRead(importedPackage.DestinationPath))
            {
                Require(wrapper.Entries.Count == 2 && wrapper.Entries[0].Name == "renamed.ipk3",
                    "An IPK3 bundle keeps its intact payload and companion files.");
                using var bytes = new MemoryStream(); using var input = wrapper.Entries[0].Open(); input.CopyTo(bytes);
                var original = await File.ReadAllBytesAsync(package);
                Require(bytes.ToArray().SequenceEqual(original), "Original package bytes must survive import.");
            }
            var sve = Path.Combine(root, "renamed-veteran.wad");
            var veteranBytes = Wad("MAP35", "I_RELB", "FXAA_F"); veteranBytes[0] = (byte)'I';
            await File.WriteAllBytesAsync(sve, veteranBytes);
            try { await library.ImportIwadAsync(sve); throw new Exception("Veteran component accepted without Strife base."); }
            catch (InvalidOperationException) { }
            Require((await library.LoadLauncherDefinitionsAsync()).Iwads.Count == 1, "Missing dependency must roll back all component rows.");
            var strife = Path.Combine(root, "my-base.wad"); var baseBytes = Wad("MAP01", "MAP33", "ENDSTRF"); baseBytes[0] = (byte)'I';
            await File.WriteAllBytesAsync(strife, baseBytes);
            await library.ImportIwadAsync(strife);
            var component = await library.ImportIwadAsync(sve);
            var portDirectory = Path.Combine(root, "port"); Directory.CreateDirectory(portDirectory);
            File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), Path.Combine(portDirectory, "TestPort.exe"));
            await library.SaveSourcePortAsync(new(null, "Test", portDirectory, "TestPort.exe", ".wad,.pk3,.ipk3", "-file", ""));
            var definitions = await library.LoadLauncherDefinitionsAsync();
            var componentDefinition = definitions.Iwads.Single(i => i.ArchiveFileName == component.FileName);
            var launcher = new NativeGameLaunchService(locator, new CapturingStarter(info =>
            {
                var arguments = info.ArgumentList.ToList();
                var basePath = arguments[arguments.IndexOf("-iwad") + 1];
                Require(File.ReadAllBytes(basePath).SequenceEqual(baseBytes), "Renamed Strife base must be used as -iwad for SVE.");
                var fileIndex = arguments.IndexOf("-file");
                Require(fileIndex >= 0 && arguments.Skip(fileIndex + 1).Any(p => File.Exists(p) && File.ReadAllBytes(p).SequenceEqual(File.ReadAllBytes(sve))), "SVE must remain a separate -file dependency.");
            }));
            try
            {
                await launcher.LaunchAsync(new DoomLauncher.Modern.Core.Launch.GameLaunchRequest(component.GameFileId, "SVE", SourcePortId: definitions.SourcePorts.Single().SourcePortId, IwadId: componentDefinition.IwadId));
                throw new Exception("Launch capture did not run.");
            }
            catch (CapturedLaunch) { }
            var referenceMod = Path.Combine(root, "conversion-with-reference.zip");
            using (var zip = ZipFile.Open(referenceMod, ZipArchiveMode.Create))
            {
                using (var wad = zip.CreateEntry("conversion.wad").Open()) wad.Write(Wad("MAP01"));
                using var reference = zip.CreateEntry("DoomLauncher667.IwadReference.json").Open();
                await System.Text.Json.JsonSerializer.SerializeAsync(reference, new
                {
                    FileName = "DOOM_MOD.WAD",
                    Md5 = componentDefinition.Md5,
                    Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(veteranBytes)),
                });
            }
            var referenced = await library.ImportAsync(referenceMod);
            await using (var connection = await new LibraryFeatureStore(locator).OpenAsync())
            {
                await using var selection = connection.CreateCommand();
                selection.CommandText = "UPDATE GameFiles SET SettingsSpecificFiles='DOOM_MOD.WAD;conversion.wad' WHERE GameFileID=$id";
                selection.Parameters.AddWithValue("$id", referenced.GameFileId);
                await selection.ExecuteNonQueryAsync();
            }
            var baseId = definitions.Iwads.Single(i => i.InternalFileName == "my-base.wad").IwadId;
            var referenceLaunch = new NativeGameLaunchService(locator, new CapturingStarter(info =>
            {
                var args = info.ArgumentList.ToList();
                var fileIndex = args.IndexOf("-file");
                Require(fileIndex >= 0 && Path.GetFileName(args[fileIndex + 1]) == "DOOM_MOD.WAD"
                    && File.ReadAllBytes(args[fileIndex + 1]).SequenceEqual(veteranBytes)
                    && Path.GetFileName(args[fileIndex + 2]) == "conversion.wad",
                    "Only a checksum-verified registered IWAD supplies the explicitly selected alias ahead of the conversion files.");
            }));
            try
            {
                await referenceLaunch.LaunchAsync(new(referenced.GameFileId, "Referenced conversion", definitions.SourcePorts.Single().SourcePortId, baseId));
                throw new Exception("Referenced IWAD launch capture did not run.");
            }
            catch (CapturedLaunch) { }
            var directLauncher = new NativeGameLaunchService(locator, new CapturingStarter(info =>
            {
                var arguments = info.ArgumentList.ToList();
                Require(File.ReadAllBytes(arguments[arguments.IndexOf("-iwad") + 1]).SequenceEqual(File.ReadAllBytes(package)),
                    "Playing an IWAD Library row without an explicit override must use its own package.");
            }));
            try
            {
                await directLauncher.LaunchAsync(new DoomLauncher.Modern.Core.Launch.GameLaunchRequest(importedPackage.GameFileId, "Square", SourcePortId: definitions.SourcePorts.Single().SourcePortId));
                throw new Exception("Direct IWAD launch capture did not run.");
            }
            catch (CapturedLaunch) { }
            var savedBaseId = definitions.Iwads.Single(i => i.InternalFileName == "my-base.wad").IwadId!.Value;
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + database))
            {
                await connection.OpenAsync(); await using var set = connection.CreateCommand();
                set.CommandText = "UPDATE GameFiles SET IWadID=$base WHERE GameFileID=$game";
                set.Parameters.AddWithValue("$base", savedBaseId); set.Parameters.AddWithValue("$game", importedPackage.GameFileId); await set.ExecuteNonQueryAsync();
            }
            var savedLauncher = new NativeGameLaunchService(locator, new CapturingStarter(info =>
            {
                var arguments = info.ArgumentList.ToList();
                Require(File.ReadAllBytes(arguments[arguments.IndexOf("-iwad") + 1]).SequenceEqual(baseBytes), "Stored base overrides must take precedence over an IWAD's own definition.");
            }));
            try { await savedLauncher.LaunchAsync(new DoomLauncher.Modern.Core.Launch.GameLaunchRequest(importedPackage.GameFileId, "Saved override", SourcePortId: definitions.SourcePorts.Single().SourcePortId)); }
            catch (CapturedLaunch) { }
            try { await directLauncher.LaunchAsync(new DoomLauncher.Modern.Core.Launch.GameLaunchRequest(importedPackage.GameFileId, "Explicit override", SourcePortId: definitions.SourcePorts.Single().SourcePortId, IwadId: definitions.Iwads.Single(i => i.ArchiveFileName == importedPackage.FileName).IwadId)); }
            catch (CapturedLaunch) { }
            Require((await library.LoadGameAsync(importedPackage.GameFileId)).IwadId == savedBaseId, "One-time launch overrides must not rewrite the saved IWAD choice.");
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + database))
            {
                await connection.OpenAsync(); await using var reset = connection.CreateCommand();
                reset.CommandText = "UPDATE GameFiles SET IWadID=NULL WHERE GameFileID=$game"; reset.Parameters.AddWithValue("$game", importedPackage.GameFileId); await reset.ExecuteNonQueryAsync();
            }
            await library.SaveIwadAsync(new(null, "Second definition", importedPackage.FileName, "other.wad"));
            try { await directLauncher.LaunchAsync(new DoomLauncher.Modern.Core.Launch.GameLaunchRequest(importedPackage.GameFileId, "Ambiguous", SourcePortId: definitions.SourcePorts.Single().SourcePortId)); throw new Exception("Ambiguous shared archive auto-selected a base."); }
            catch (InvalidOperationException error) when (error.Message.Contains("Mehrere IWAD-Definitionen")) { }
            var originalWad = Path.Combine(root, "unregistered-original.wad"); var originalBytes = Wad("E1M1"); originalBytes[0]=(byte)'I';
            await File.WriteAllBytesAsync(originalWad, originalBytes);
            var originalMod = await library.ImportAsync(originalWad);
            try { await library.RefreshGameFromLocalArchiveAsync(originalMod.GameFileId); throw new Exception("Original IWAD accepted for Mod metadata refresh before registration."); }
            catch (InvalidOperationException) { }
            Console.WriteLine("PASS 45 ordered UZDoom identities, exact edition/version and aliases; renamed IPK3 and IWAD identity; PWAD lookalikes excluded; unknown version remains blank");
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    private static async Task VerifyPackagesWithSevenZipDataAsync(string root)
    {
        // Tiny 7-Zip fixtures containing one synthetic text file each.
        const string mod = "N3q8ryccAAT6aSQ5GwAAAAAAAABiAAAAAAAAAK7BKXwBABZTeW50aGV0aWMgbW9kIHJlc291cmNlcwABBAYAAQkbAAcLAQABISEBAAwXAAgKAeKs4s0AAAUBGQwAAAAAAAAAAAAAAAARGQBNAE8ARABJAE4ARgBPAC4AdAB4AHQAAAAZAgAAFAoBAJm1uwZbg90BFQYBACAAAAAAAA==";
        const string standalone = "N3q8ryccAATUZQTVOgAAAAAAAABaAAAAAAAAAOeNq+IBADVJV2FkIHsgTmFtZSA9ICJTeW50aGV0aWMgc3RhbmRhbG9uZSI7IEdhbWUgPSAiRG9vbSI7IH0AAQQGAAEJOgAHCwEAASEhAQAMNgAICgEpySE0AAAFARkMAAAAAAAAAAAAAAAAERMASQBXAEEARABJAE4ARgBPAAAAGQAUCgEAuwO8BluD3QEVBgEAIAAAAAAA";
        var archive = Path.Combine(root, "sevenzip-package.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            using (var stream = zip.CreateEntry("mod.pk3").Open()) stream.Write(Convert.FromBase64String(mod));
            using (var stream = zip.CreateEntry("standalone.pk3").Open()) stream.Write(Convert.FromBase64String(standalone));
        }
        var candidates = await IwadVersionDetector.ScanArchiveAsync(archive, default, forModScan: true);
        Require(candidates.Count == 1 && candidates[0].SuggestedName == "Synthetic standalone" && candidates[0].InternalFileName == "standalone.pk3",
            "7-Zip data under a PK3 extension must preserve the difference between mods and declared standalone games.");
    }

    private static async Task VerifyRegisteredModArchiveAsync(string root)
    {
        Directory.CreateDirectory(root);
        var db = Path.Combine(root, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), db);
        var locator = new Locator(db);
        var library = new SqliteNativeLibraryService(locator);
        var setup = new FirstSetupService(locator, library);
        await setup.EnsureManagedLayoutAsync();
        var bytes = Wad("MAP01");
        bytes[0] = (byte)'I';
        var raw = Path.Combine(root, "base.wad");
        await File.WriteAllBytesAsync(raw, bytes);
        var imported = await library.ImportIwadAsync(raw);
        var mods = Path.Combine(root, (await library.LoadSettingsAsync()).GameFileDirectory, "Mods");
        var registeredPath = Path.Combine(mods, "registered.zip");
        File.Copy(imported.DestinationPath, registeredPath);
        var otherPath = Path.Combine(mods, "new-archive.zip");
        File.Copy(imported.DestinationPath, otherPath);
        await using (var connection = await new LibraryFeatureStore(locator).OpenAsync())
        {
            await using var update = connection.CreateCommand();
            update.CommandText = "UPDATE GameFiles SET FileName='Mods\\registered.zip' WHERE GameFileID=$id";
            update.Parameters.AddWithValue("$id", imported.GameFileId);
            await update.ExecuteNonQueryAsync();
        }
        var candidate = (await IwadVersionDetector.ScanArchiveAsync(registeredPath, default)).Single();
        var preflight = await setup.InspectModsForIwadsAsync(default);
        Require(preflight.Prompts.Count == 1 && preflight.Prompts[0].FileName == "new-archive.zip",
            "The mod scanner must offer a new archive but skip the already registered member at its verified path.");
        var result = await setup.ScanModsAsync();
        Require(result.Warnings.Count == 1 && result.Warnings[0].Contains("new-archive.zip", StringComparison.Ordinal)
            && (await library.LoadGameAsync(imported.GameFileId)).FileName == "Mods\\registered.zip",
            "The direct mod scan must not re-register or displace the known archive.");
        File.Delete(registeredPath);
        bytes = Wad("MAP01", "MAP02");
        bytes[0] = (byte)'I';
        using (var zip = ZipFile.Open(registeredPath, ZipArchiveMode.Create))
        using (var wad = zip.CreateEntry(candidate.InternalFileName).Open()) wad.Write(bytes);
        var changed = await setup.InspectModsForIwadsAsync(default);
        Require(changed.Prompts.Count == 2, "A changed IWAD checksum must still be surfaced under an already registered path.");
        Console.WriteLine("PASS The mod scanner suppresses repeat prompts for a checksum-verified IWAD already registered at that path.");
    }

    internal static byte[] Wad(params string[] names)
    {
        using var memory = new MemoryStream(); using var writer = new BinaryWriter(memory);
        writer.Write(Encoding.ASCII.GetBytes("PWAD")); writer.Write(names.Length); writer.Write(12);
        foreach (var name in names)
        {
            writer.Write(12); writer.Write(0);
            writer.Write(Encoding.ASCII.GetBytes(name.PadRight(8, '\0')));
        }
        return memory.ToArray();
    }
    private sealed class CapturedLaunch : Exception { }
    private sealed class CapturingStarter(Action<System.Diagnostics.ProcessStartInfo> verify) : IProcessStarter
    {
        public IGameLaunchSession Start(System.Diagnostics.ProcessStartInfo info) { verify(info); throw new CapturedLaunch(); }
    }
    private sealed class Locator(string database) : IDoomLauncherDatabaseLocator { public string FindDatabase() => database; }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
