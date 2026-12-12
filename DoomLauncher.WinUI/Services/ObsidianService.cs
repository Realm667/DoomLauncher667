using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DoomLauncher.WinUI.Services;

public interface IObsidianService
{
    string InstallDirectory { get; }

    Task<ObsidianInstallation> DetectAsync(
        CancellationToken cancellationToken = default);

    Task<ObsidianGenerationResult> GenerateAsync(
        ObsidianGenerationOptions options,
        IProgress<ObsidianGenerationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public sealed class ObsidianService(
    IDoomLauncherDatabaseLocator databaseLocator,
    INativeLibraryService libraryService) : IObsidianService
{
    internal const string GeneratedCollectionName = "Generated";

    private static readonly Regex ProgressPattern = new(
        @"(?<!\d)(?<value>\d{1,3})(?:\.\d+)?\s*%",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SeedPattern = new(
        @"^\s*seed\s*=\s*(?<value>.+?)\s*$",
        RegexOptions.Compiled
        | RegexOptions.CultureInvariant
        | RegexOptions.IgnoreCase);

    public string InstallDirectory => Path.Combine(
        Path.GetDirectoryName(databaseLocator.FindDatabase())!,
        "Data",
        "Tools",
        "Obsidian");

    public Task<ObsidianInstallation> DetectAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(InstallDirectory);
        var executable = Directory
            .EnumerateFiles(
                InstallDirectory,
                "obsidian.exe",
                SearchOption.AllDirectories)
            .OrderBy(path => path.Count(character =>
                character == Path.DirectorySeparatorChar))
            .ThenByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (executable is null)
        {
            return Task.FromResult(new ObsidianInstallation(
                false,
                InstallDirectory,
                string.Empty,
                string.Empty));
        }

        var version = string.Empty;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(executable);
            version = DatabaseTextSanitizer.SingleLine(
                string.IsNullOrWhiteSpace(info.ProductVersion)
                    ? info.FileVersion
                    : info.ProductVersion);
        }
        catch
        {
            // Version resources are optional in community builds.
        }

        return Task.FromResult(new ObsidianInstallation(
            true,
            InstallDirectory,
            executable,
            version));
    }

    public async Task<ObsidianGenerationResult> GenerateAsync(
        ObsidianGenerationOptions options,
        IProgress<ObsidianGenerationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (options.Seed <= 0)
        {
            options = options with
            {
                Seed = Random.Shared.Next(1, int.MaxValue),
            };
        }
        var installation = await DetectAsync(cancellationToken);
        if (!installation.IsAvailable)
        {
            throw new FileNotFoundException(
                "Obsidian was not found in the portable tools directory.",
                InstallDirectory);
        }

        progress?.Report(new ObsidianGenerationProgress(
            0.03,
            "Preparing Obsidian batch"));
        var databaseDirectory = Path.GetDirectoryName(databaseLocator.FindDatabase())!;
        var dataDirectory = Path.Combine(databaseDirectory, "Data");
        var workingDirectory = Path.Combine(dataDirectory, "Temp", "Obsidian");
        var homeDirectory = Path.Combine(dataDirectory, "UserState", "Obsidian");
        var generatedDirectory = Path.Combine(dataDirectory, "Mods", "Generated");
        Directory.CreateDirectory(workingDirectory);
        Directory.CreateDirectory(homeDirectory);
        Directory.CreateDirectory(generatedDirectory);

        var safeBaseName = SanitizeFileName(options.OutputName);
        if (new[] { ".wad", ".zip", ".pk3", ".pk7" }.Contains(
                Path.GetExtension(safeBaseName),
                StringComparer.OrdinalIgnoreCase))
        {
            safeBaseName = Path.GetFileNameWithoutExtension(safeBaseName);
        }
        if (string.IsNullOrWhiteSpace(safeBaseName))
        {
            safeBaseName = $"Obsidian-{DateTime.Now:yyyyMMdd-HHmmss}";
        }
        var temporaryOutputStem = $"{safeBaseName}-{Guid.NewGuid():N}";
        var temporaryOutput = Path.Combine(
            workingDirectory,
            temporaryOutputStem + ".wad");
        var logPath = Path.Combine(
            workingDirectory,
            $"obsidian-{Guid.NewGuid():N}.log");

        var outputLines = new Queue<string>();
        string? fatalOutput = null;
        string? actualSeed = null;
        var lastProgressReport = DateTimeOffset.MinValue;
        double reportedProgress = 0.12;
        int? importedGameId = null;
        var completed = false;
        using var generatedFiles = new FileChangeJournal(databaseDirectory, "Generate");
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = installation.ExecutablePath,
                WorkingDirectory = Path.GetDirectoryName(
                    installation.ExecutablePath)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
            EnableRaisingEvents = true,
        };
        process.StartInfo.ArgumentList.Add("--home");
        process.StartInfo.ArgumentList.Add(homeDirectory);
        process.StartInfo.ArgumentList.Add("--install");
        process.StartInfo.ArgumentList.Add(Path.GetDirectoryName(
            installation.ExecutablePath)!);
        process.StartInfo.ArgumentList.Add("--log");
        process.StartInfo.ArgumentList.Add(logPath);
        process.StartInfo.ArgumentList.Add("--keep");
        process.StartInfo.ArgumentList.Add("--batch");
        process.StartInfo.ArgumentList.Add(temporaryOutput);
        process.StartInfo.ArgumentList.Add("--verbose");
        foreach (var setting in BuildBatchSettings(options))
            process.StartInfo.ArgumentList.Add(setting);

        void CaptureLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;
            lock (outputLines)
            {
                outputLines.Enqueue(line);
                while (outputLines.Count > 18)
                    outputLines.Dequeue();
            var match = ProgressPattern.Match(line);
            var value = match.Success
                && double.TryParse(
                    match.Groups["value"].Value,
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out var parsed)
                ? Math.Clamp(parsed / 100d, 0, 1)
                : 0.35;
            var now = DateTimeOffset.UtcNow;
            if (match.Success || now - lastProgressReport >= TimeSpan.FromMilliseconds(200))
            {
                lastProgressReport = now;
                reportedProgress = Math.Max(reportedProgress, 0.12 + (value * 0.68));
                progress?.Report(new ObsidianGenerationProgress(
                    reportedProgress,
                    line.Trim()));
            }
            if (line.Contains("FAILED!", StringComparison.OrdinalIgnoreCase)
                || line.Contains("FATAL ERROR", StringComparison.OrdinalIgnoreCase)
                || line.Contains("OBSIDIAN ERROR", StringComparison.OrdinalIgnoreCase))
            {
                fatalOutput = line.Trim();
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch
                {
                }
            }
            var seedMatch = SeedPattern.Match(line);
            if (seedMatch.Success)
                actualSeed = seedMatch.Groups["value"].Value.Trim();
            }
        }

        process.OutputDataReceived += (_, args) => CaptureLine(args.Data);
        process.ErrorDataReceived += (_, args) => CaptureLine(args.Data);
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Obsidian could not be started.");
            progress?.Report(new ObsidianGenerationProgress(
                0.12,
                "Generating level in Obsidian"));
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch
                {
                }
            });
            try { await process.WaitForExitAsync(cancellationToken); }
            catch (OperationCanceledException)
            {
                // Wait for the killed child to release its output before cleanup.
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }
            if (process.ExitCode != 0 || !string.IsNullOrWhiteSpace(fatalOutput))
            {
                string details;
                lock (outputLines)
                    details = string.Join(Environment.NewLine, outputLines);
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(details)
                        ? $"Obsidian exited with code {process.ExitCode}."
                        : details);
            }

            if (!File.Exists(temporaryOutput))
            {
                var candidate = Directory
                    .EnumerateFiles(workingDirectory, "*", SearchOption.TopDirectoryOnly)
                    .Where(path => Path.GetFileNameWithoutExtension(path)
                            .Equals(
                                temporaryOutputStem,
                                StringComparison.OrdinalIgnoreCase)
                        && new[] { ".wad", ".zip", ".pk3", ".pk7" }
                        .Contains(
                            Path.GetExtension(path),
                            StringComparer.OrdinalIgnoreCase))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (candidate is null)
                    throw new FileNotFoundException("Obsidian did not create an output WAD.");
                temporaryOutput = candidate;
            }

            var outputMaps = await Task.Run(() => MapNameExtractor.ExtractAsync(temporaryOutput, cancellationToken), cancellationToken);
            ValidateGeneratedMaps(options, outputMaps);
            await OperationProgress<ObsidianGenerationProgress>.BeforeCommitAsync(progress, cancellationToken);
            progress?.Report(new ObsidianGenerationProgress(
                0.84,
                "Importing generated level"));
            var destinationPath = FindAvailablePath(
                generatedDirectory,
                safeBaseName,
                Path.GetExtension(temporaryOutput));
            generatedFiles.Track(destinationPath);
            File.Move(temporaryOutput, destinationPath);
            var import = await libraryService.ImportAsync(
                destinationPath,
                cancellationToken);
            importedGameId = import.GameFileId;
            var generatedAt = DateTime.Now;
            var effectiveSeed = string.IsNullOrWhiteSpace(actualSeed)
                ? "not reported"
                : actualSeed;
            var mapCount = await libraryService.UpdateGeneratedMetadataAsync(
                import.GameFileId,
                import.DestinationPath,
                "Obsidian Level Maker",
                BuildGeneratedDescription(
                    options,
                    installation.Version,
                    effectiveSeed,
                    generatedAt),
                generatedAt,
                cancellationToken);
            await ApplyLaunchDefinitionsAsync(
                import.GameFileId,
                options,
                cancellationToken);
            await AddToGeneratedCollectionAsync(
                import.GameFileId,
                cancellationToken);
            generatedFiles.Commit();
            completed = true;
            progress?.Report(new ObsidianGenerationProgress(
                1,
                "Generated level imported"));
            return new ObsidianGenerationResult(
                import.GameFileId,
                import.FileName,
                import.DestinationPath,
                installation.Version,
                effectiveSeed,
                mapCount,
                generatedAt);
        }
        catch
        {
            if (importedGameId.HasValue)
                await libraryService.DeleteGameAsync(importedGameId.Value, deletePhysicalFiles: true, CancellationToken.None);
            throw;
        }
        finally
        {
            // Failed runs retain their diagnostic log in Data/Temp/Obsidian.
            if (completed) TryDelete(logPath);
            TryDelete(temporaryOutput);
            foreach (var extension in new[] { ".zip", ".pk3", ".pk7" })
                TryDelete(Path.Combine(workingDirectory, temporaryOutputStem + extension));
        }
    }

    internal static void ValidateGeneratedMaps(ObsidianGenerationOptions options, IReadOnlyList<string> maps)
    {
        if (maps.Count == 0)
            throw new InvalidDataException("Obsidian did not produce any playable maps.");
        if (options.Length == "single" && maps.Count != 1)
            throw new InvalidDataException($"Obsidian produced {maps.Count} maps instead of a single level.");
        var episodic = options.Game is "doom1" or "ultdoom" or "heretic";
        var pattern = episodic ? @"^E\d+M\d+$" : @"^MAP\d+$";
        if (maps.Any(map => !Regex.IsMatch(map, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            throw new InvalidDataException($"Obsidian's map format does not match the selected game ({options.Game}).");
    }

    private async Task ApplyLaunchDefinitionsAsync(
        int gameFileId,
        ObsidianGenerationOptions options,
        CancellationToken cancellationToken)
    {
        var definitions = await libraryService.LoadLauncherDefinitionsAsync(
            cancellationToken);
        var inferred = InferLaunchDefinitions(options, definitions);
        if (!inferred.IwadId.HasValue && !inferred.SourcePortId.HasValue)
            return;
        var game = await libraryService.LoadGameAsync(gameFileId, cancellationToken);
        await libraryService.UpdateGameAsync(
            game with
            {
                IwadId = inferred.IwadId ?? game.IwadId,
                SourcePortId = inferred.SourcePortId ?? game.SourcePortId,
            },
            cancellationToken);
    }

    internal static InferredLaunchDefinitions InferLaunchDefinitions(
        ObsidianGenerationOptions options,
        LauncherDefinitionsData definitions)
    {
        var game = options.Game switch
        {
            "doom1" => "Doom",
            "ultdoom" => "The Ultimate Doom",
            "tnt" => "TNT: Evilution",
            "plutonia" => "Final Doom: Plutonia",
            "heretic" => "Heretic",
            _ => "Doom II",
        };
        var sourcePort = options.Port switch
        {
            "zdoom" => "UZDoom GZDoom QZDoom ZDoom",
            "edge" => "EDGE 3DGE",
            _ => "Boom MBF PrBoom DSDA-Doom Eternity",
        };
        return LaunchDefinitionMatcher.Infer(
            new ArchiveTextMetadata(
                string.Empty,
                string.Empty,
                string.Empty,
                null,
                game,
                sourcePort),
            definitions);
    }

    private async Task AddToGeneratedCollectionAsync(
        int gameFileId,
        CancellationToken cancellationToken)
    {
        var collections = await libraryService.LoadGameCollectionsAsync(
            gameFileId,
            cancellationToken);
        var generated = collections.Collections.FirstOrDefault(collection =>
            collection.Name.Equals(GeneratedCollectionName, StringComparison.OrdinalIgnoreCase));
        if (generated is null)
        {
            await libraryService.CreateCollectionAsync(GeneratedCollectionName, cancellationToken);
            collections = await libraryService.LoadGameCollectionsAsync(
                gameFileId,
                cancellationToken);
            generated = collections.Collections.First(collection =>
                collection.Name.Equals(GeneratedCollectionName, StringComparison.OrdinalIgnoreCase));
        }
        var selected = collections.SelectedTagIds.ToHashSet();
        selected.Add(generated.TagId);
        await libraryService.SaveGameCollectionsAsync(
            gameFileId,
            selected,
            null,
            cancellationToken);
    }

    internal static IReadOnlyList<string> BuildBatchSettings(
        ObsidianGenerationOptions options)
    {
        var seed = options.Seed > 0
            ? options.Seed
            : Random.Shared.Next(1, int.MaxValue);
        return
        [
            $"seed={seed}",
            $"game={options.Game}",
            $"port={options.Port}",
            $"length={options.Length}",
            $"theme={options.Theme}",
            $"float_size={options.MapSize}",
            $"outdoors={options.Outdoors}",
            $"caves={options.Caves}",
            $"liquids={options.Liquids}",
            $"hallways={options.Hallways}",
            $"steepness={options.Steepness}",
            $"float_mons={options.Monsters}",
            $"float_strength={options.MonsterStrength}",
            $"bosses={options.Bosses}",
            $"traps={options.Traps}",
            $"cages={options.Cages}",
            $"health={options.Health}",
            $"ammo={options.Ammo}",
            $"weapons={options.Weapons}",
            "@compress_output=0",
            $"@sky_generator={(options.GenerateSky ? 1 : 0)}",
            $"@music_swapper={(options.GenerateMusic ? 1 : 0)}",
        ];
    }

    internal static string BuildGeneratedDescription(
        ObsidianGenerationOptions options,
        string version,
        string seed,
        DateTime generatedAt)
    {
        var displayVersion = string.IsNullOrWhiteSpace(version)
            ? "unknown version"
            : version;
        var requestedSeed = options.Seed.ToString(CultureInfo.InvariantCulture);
        var seedLines = seed == "not reported"
            ? new[] { "Effective seed: not reported by Obsidian (not verified)", $"Requested seed: {requestedSeed}" }
            : seed.Equals(
            requestedSeed,
            StringComparison.OrdinalIgnoreCase)
            ? new[] { $"Seed: {seed}" }
            : new[]
            {
                $"Effective seed: {seed}",
                $"Requested seed: {requestedSeed}",
                "Note: This Obsidian build replaced the requested seed during batch initialization.",
            };
        return $$"""
            Generated with Obsidian Level Maker {{displayVersion}} on {{generatedAt:yyyy-MM-dd}}.

            Generation
            {{string.Join(Environment.NewLine, seedLines)}}
            Game: {{FormatSettingValue(options.Game)}}
            Compatibility: {{FormatSettingValue(options.Port)}}
            Length: {{FormatSettingValue(options.Length)}}
            Theme: {{FormatSettingValue(options.Theme)}}

            Architecture
            Map size: {{FormatSettingValue(options.MapSize)}}
            Outdoors: {{FormatSettingValue(options.Outdoors)}}
            Caves: {{FormatSettingValue(options.Caves)}}
            Liquids: {{FormatSettingValue(options.Liquids)}}
            Hallways: {{FormatSettingValue(options.Hallways)}}
            Steepness: {{FormatSettingValue(options.Steepness)}}

            Combat
            Monsters: {{FormatSettingValue(options.Monsters)}}
            Monster strength: {{FormatSettingValue(options.MonsterStrength)}}
            Bosses: {{FormatSettingValue(options.Bosses)}}
            Traps: {{FormatSettingValue(options.Traps)}}
            Cages: {{FormatSettingValue(options.Cages)}}

            Pickups
            Health: {{FormatSettingValue(options.Health)}}
            Ammo: {{FormatSettingValue(options.Ammo)}}
            Weapons: {{FormatSettingValue(options.Weapons)}}

            Modules
            Sky generator: {{(options.GenerateSky ? "enabled" : "disabled")}}
            Music swapper: {{(options.GenerateMusic ? "enabled" : "disabled")}}
            """;
    }

    private static string FormatSettingValue(string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        var display = normalized switch
        {
            "doom1" => "Doom",
            "doom2" => "Doom II",
            "ultdoom" => "The Ultimate Doom",
            "tnt" => "TNT: Evilution",
            "plutonia" => "Final Doom: Plutonia",
            "zdoom" => "ZDoom / GZDoom / UZDoom / QZDoom",
            "boom" => "Boom compatible",
            "edge" => "EDGE / 3DGE",
            "single" => "Single level",
            "game" => "Full game",
            "epi" => "Episode",
            "mostly" => "Mostly random",
            "jumble" => "Completely random",
            "bit_more" => "A bit more",
            _ => normalized.Replace('_', ' '),
        };
        return display.Length == 0 || !char.IsLetter(display[0])
            ? display
            : char.ToUpperInvariant(display[0]) + display[1..];
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        return new string(value.Trim()
            .Where(character => !invalid.Contains(character))
            .ToArray())
            .TrimEnd('.', ' ');
    }

    private static string FindAvailablePath(
        string directory,
        string baseName,
        string extension)
    {
        var path = Path.Combine(directory, baseName + extension);
        for (var suffix = 2; File.Exists(path); suffix++)
            path = Path.Combine(directory, $"{baseName} ({suffix}){extension}");
        return path;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}

public sealed record ObsidianInstallation(
    bool IsAvailable,
    string InstallDirectory,
    string ExecutablePath,
    string Version)
{
    public string DisplayVersion => string.IsNullOrWhiteSpace(Version)
        ? string.Empty
        : $"v{Version}";
}

public sealed record ObsidianGenerationOptions(
    string OutputName,
    string Game,
    string Port,
    string Length,
    string Theme,
    int Seed,
    string MapSize,
    string Outdoors,
    string Caves,
    string Liquids,
    string Hallways,
    string Steepness,
    string Monsters,
    string MonsterStrength,
    string Bosses,
    string Traps,
    string Cages,
    string Health,
    string Ammo,
    string Weapons,
    bool GenerateSky,
    bool GenerateMusic);

public sealed record ObsidianGenerationProgress(double Value, string Status);

public sealed record ObsidianGenerationResult(
    int GameFileId,
    string FileName,
    string DestinationPath,
    string ObsidianVersion,
    string Seed,
    int MapCount,
    DateTime GeneratedAt);
