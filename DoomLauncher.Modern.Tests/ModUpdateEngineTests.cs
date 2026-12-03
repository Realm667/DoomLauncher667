using System.Diagnostics;
using System.IO.Compression;
using DoomLauncher.Modern.Core.Launch;
using DoomLauncher.WinUI.Services;

internal static class ModUpdateEngineTests
{
    internal static async Task VerifyReferencedEngineAsync(string database, int gameId, string save)
    {
        var root = Path.GetDirectoryName(database)!;
        var originalSaveHash = await SaveGameService.HashAsync(save);
        string? generatedSave = null;
        foreach (var runName in new[] { "map", "resume" })
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var starter = new ReferencedEngineStarter(root, runName);
            var launcher = new NativeGameLaunchService(new Locator(database), starter);
            var result = await launcher.LaunchAsync(new(gameId, "Doom to Heretic", Map: generatedSave is null ? "MAP01" : null,
                SaveGamePath: generatedSave), timeout.Token);
            await result.Session.WaitForExitAsync(timeout.Token);
            var log = await File.ReadAllTextAsync(Path.Combine(root, runName + ".log"));
            if (!log.Contains("DL667_REFERENCED_IWAD", StringComparison.Ordinal)
                || !log.Contains("DOOM_MOD.WAD", StringComparison.Ordinal)
                || !log.Contains("MAP01 -", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The engine did not finish loading the referenced conversion: " + runName);
            generatedSave ??= Directory.GetFiles(Path.Combine(root, "Data", "SaveGames"), "iwad-reference-test.zds", SearchOption.AllDirectories).Single();
            Console.WriteLine($"PASS UZDoom loaded the referenced IWAD and {runName} (MAP01)");
        }
        if (await SaveGameService.HashAsync(save) != originalSaveHash) throw new InvalidOperationException("The existing save was changed.");
    }

    internal static async Task RunAsync(string engine, string iwad, string fixture)
    {
        var root = Path.Combine(fixture, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var db = Path.Combine(root, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), db);
        var locator = new Locator(db);
        var library = new SqliteNativeLibraryService(locator);
        await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();
        await library.UpdateSettingsAsync((await library.LoadSettingsAsync()) with { ImportScreenshots = true });
        await library.ImportIwadAsync(iwad);

        var engineDirectory = Path.Combine(root, "engine");
        Directory.CreateDirectory(engineDirectory);
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(engine)!))
            File.Copy(file, Path.Combine(engineDirectory, Path.GetFileName(file)));
        var config = Path.Combine(root, "engine.ini");
        await File.WriteAllTextAsync(config, "[LastRun]\nVersion=225\n[GlobalSettings]\nvid_fullscreen=false\ni_pauseinbackground=false\n");
        var script = Path.Combine(root, "commands.cfg");
        await File.WriteAllTextAsync(script, "wait 25; echo DL667_MOD_UPDATE_READY; screenshot; wait 20; quit\n");
        await library.SaveSourcePortAsync(new(null, "Version test UZDoom", engineDirectory, Path.GetFileName(engine),
            ".wad,.pk3", "-file", $"-noautoload -noautoexec -nosound -nomusic -nojoy -nomonsters -window -config \"{config}\" -exec \"{script}\"",
            ScreenshotSupport: "Manual", ScreenshotDirectories: engineDirectory, StatisticsAdapter: "ZDoomSave"));
        var definitions = await library.LoadLauncherDefinitionsAsync();
        var port = definitions.SourcePorts.Single();
        var game = definitions.Iwads.Single();
        var mod = Path.Combine(root, "versioned.pk3");
        WriteMod(mod, "First version");
        var first = await library.ImportAsync(mod);
        await library.UpdateGameAsync((await library.LoadGameAsync(first.GameFileId)) with { SourcePortId = port.SourcePortId, IwadId = game.IwadId });
        WriteMod(mod, "Second version");
        var second = await library.UpdateModArchiveAsync(first.GameFileId, mod, keepOldVersion: true);

        var launchStarts = new List<double>();
        var exitUpdates = new List<double>();
        for (var run = 0; run < 6; run++)
        {
            var (entry, marker) = run % 2 == 0 ? (first, "First version") : (second, "Second version");
            var logName = $"version-start-{run}.log";
            var clock = Stopwatch.StartNew();
            var starter = new EngineStarter(engineDirectory, logName, clock);
            var launcher = new NativeGameLaunchService(locator, starter);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var launch = await launcher.LaunchAsync(new GameLaunchRequest(entry.GameFileId, marker, Map: "MAP01"), timeout.Token);
            await launch.Session.WaitForExitAsync(timeout.Token);
            launchStarts.Add(starter.StartMilliseconds);
            exitUpdates.Add(clock.Elapsed.TotalMilliseconds - starter.ExitMilliseconds);
            var logPath = Path.Combine(engineDirectory, logName);
            if (!File.Exists(logPath))
                logPath = Path.Combine(engineDirectory, $"log-{logName.Replace('.', '-')}.txt");
            var log = await File.ReadAllTextAsync(logPath, timeout.Token);
            if (!log.Contains(marker, StringComparison.Ordinal) || !log.Contains("DL667_MOD_UPDATE_READY", StringComparison.Ordinal))
                throw new InvalidOperationException("The configured engine did not finish loading the expected version: " + marker);
            if ((await library.LoadGameMediaAsync(entry.GameFileId)).Screenshots.Count == 0)
                throw new InvalidOperationException("The screenshot was not imported for " + marker);
            Console.WriteLine($"PASS {marker}, run {run + 1}; to process start {launchStarts[^1]:F1} ms; post-exit session update {exitUpdates[^1]:F1} ms.");
        }
        static double Median(IEnumerable<double> values) => values.Order().ElementAt(2);
        Console.WriteLine($"Fresh launch {launchStarts[0]:F1} ms / exit work {exitUpdates[0]:F1} ms; warm median over five launches: {Median(launchStarts.Skip(1)):F1} / {Median(exitUpdates.Skip(1)):F1} ms. {root}");
    }

    private static void WriteMod(string path, string version)
    {
        File.Delete(path);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(archive.CreateEntry("MAPINFO").Open());
        writer.Write($"map MAP01 \"{version}\" {{ next=\"MAP02\" }}\n");
    }

    private sealed record Locator(string Database) : IDoomLauncherDatabaseLocator
    {
        public string FindDatabase() => Database;
    }

    private sealed class ReferencedEngineStarter(string root, string runName) : IProcessStarter
    {
        public IGameLaunchSession Start(ProcessStartInfo info)
        {
            if (!Path.GetFullPath(info.FileName).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The engine test must run inside its isolated copy.");
            var config = Path.Combine(root, "uzdoom-test.ini");
            File.WriteAllText(config, "[LastRun]\nVersion=225\n[GlobalSettings]\nvid_fullscreen=false\ni_pauseinbackground=false\n");
            var commands = Path.Combine(root, "commands.cfg");
            File.WriteAllText(commands, runName == "map"
                ? "wait 35; save iwad-reference-test.zds; wait 20; echo DL667_REFERENCED_IWAD; quit\n"
                : "wait 40; echo DL667_REFERENCED_IWAD; quit\n");
            foreach (var value in new[] { "-noautoload", "-noautoexec", "-nosound", "-nomusic", "-nojoy", "-window", "-stdout",
                "-config", config, "-exec", commands }) info.ArgumentList.Add(value);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.WindowStyle = ProcessWindowStyle.Hidden;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            var process = Process.Start(info) ?? throw new InvalidOperationException("The test engine did not start.");
            return new ReferencedEngineSession(process, Path.Combine(root, runName + ".log"));
        }

        private sealed class ReferencedEngineSession(Process process, string log) : IGameLaunchSession
        {
            private readonly Task<string> _output = process.StandardOutput.ReadToEndAsync();
            private readonly Task<string> _errors = process.StandardError.ReadToEndAsync();
            public int ProcessId => process.Id;
            public async Task WaitForExitAsync(CancellationToken cancellationToken)
            {
                using (process)
                {
                    try { await process.WaitForExitAsync(cancellationToken); }
                    catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
                    finally { await File.WriteAllTextAsync(log, await _output + "\n" + await _errors); }
                    if (process.ExitCode != 0) throw new InvalidOperationException($"Engine exited with code {process.ExitCode}.");
                }
            }
        }
    }

    private sealed class EngineStarter(string directory, string logName, Stopwatch clock) : IProcessStarter
    {
        public double StartMilliseconds { get; private set; }
        public double ExitMilliseconds { get; private set; }

        public IGameLaunchSession Start(ProcessStartInfo info)
        {
            if (!info.WorkingDirectory.Equals(directory, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The engine test must run inside its isolated copy.");
            info.CreateNoWindow = true;
            info.WindowStyle = ProcessWindowStyle.Hidden;
            info.ArgumentList.Add("+logfile");
            info.ArgumentList.Add(logName);
            info.ArgumentList.Add("+screenshot_dir");
            // The console interprets sequences such as \c5 in a Windows path as text color escapes.
            info.ArgumentList.Add(directory.Replace('\\', '/'));
            var process = Process.Start(info) ?? throw new InvalidOperationException("The test engine did not start.");
            StartMilliseconds = clock.Elapsed.TotalMilliseconds;
            return new Session(process, () => ExitMilliseconds = clock.Elapsed.TotalMilliseconds);
        }

        private sealed class Session(Process process, Action onExit) : IGameLaunchSession
        {
            public int ProcessId => process.Id;
            public async Task WaitForExitAsync(CancellationToken cancellationToken)
            {
                using (process)
                {
                    try { await process.WaitForExitAsync(cancellationToken); }
                    catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
                    onExit();
                    if (process.ExitCode != 0) throw new InvalidOperationException($"Engine exited with code {process.ExitCode}.");
                }
            }
        }
    }
}
