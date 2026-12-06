using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace DoomLauncher.WinUI.Services;

internal sealed record MapPreviewCaptureProgress(int Completed, int Total);
internal sealed record MapPreviewCaptureResult(int Completed, int Total);

internal static class MapPreviewCapture
{
    private const string CaptureMarker = "DL667_CAPTURE_";
    private const string RenderMarker = "DL667_RENDERED_";

    internal static string GameDirectory(string databasePath, int gameFileId) => Path.Combine(
        Path.GetDirectoryName(databasePath)!, "Data", "MapPreviews", gameFileId.ToString(CultureInfo.InvariantCulture));

    internal static string ArchiveDirectory(string databasePath, int gameFileId, string archivePath)
    {
        var archive = new FileInfo(archivePath);
        return Path.Combine(GameDirectory(databasePath, gameFileId), $"{archive.Length:x}-{archive.LastWriteTimeUtc.Ticks:x}");
    }

    internal static string? ImagePath(string directory, string map) =>
        IsMapName(map) ? Path.Combine(directory, map.ToUpperInvariant() + ".jpg") : null;

    internal static IReadOnlyList<string> ImageFiles(string directory) => Directory.Exists(directory)
        ? Directory.EnumerateFiles(directory, "*.jpg")
            .Where(path => IsMapName(Path.GetFileNameWithoutExtension(path)))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToArray()
        : [];

    internal static IReadOnlyList<string> ImagePaths(string directory) =>
        ImageFiles(directory).Select(path => new Uri(path).AbsoluteUri).ToArray();

    private static bool IsMapName(string map) => map.Length is > 0 and <= 8
        && map.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    private static string[] CaptureNames(IReadOnlyList<string> maps) =>
        maps.Select(map => map.ToUpperInvariant()).Distinct().ToArray();

    internal static MapPreviewCaptureResult? GetCachedResult(string directory, IReadOnlyList<string> maps)
    {
        var allNames = CaptureNames(maps);
        var names = allNames.Where(IsMapName).ToArray();
        return names.All(map => File.Exists(ImagePath(directory, map))) ? new(names.Length, allNames.Length) : null;
    }

    internal static async Task<MapPreviewCaptureResult> RunAsync(string executable, IReadOnlyList<string> launchArguments,
        string scratch, string destination, IReadOnlyList<string> maps, IProgress<MapPreviewCaptureProgress> progress,
        CancellationToken cancellationToken)
    {
        var allNames = CaptureNames(maps);
        var names = allNames.Where(IsMapName).ToArray();
        var missing = names.Where(map => !File.Exists(ImagePath(destination, map))).ToArray();
        var completed = names.Length - missing.Length;
        progress.Report(new(completed, allNames.Length));
        if (missing.Length == 0) return new(completed, allNames.Length);

        Directory.CreateDirectory(destination);
        var monitor = Path.Combine(scratch, "preview-frames.pk3");
        WriteRenderMonitor(monitor);
        var pending = missing.ToHashSet(StringComparer.Ordinal);
        foreach (var waitTics in new[] { 10, 35, 90 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = missing.Where(pending.Contains).ToArray();
            var directory = Path.Combine(scratch, $"capture-{waitTics}");
            Directory.CreateDirectory(directory);
            var script = Path.Combine(directory, "capture.cfg");
            var trace = Path.Combine(directory, "log-map-preview.txt");
            // A hidden window can advance map tics without drawing, and a slow load can catch up several tics per frame.
            var commands = new List<string> { "logfile map-preview", "vid_activeinbackground true", "screenblocks 12",
                "crosshair 0", "crosshairon false", "r_drawplayersprites false", "show_messages false", "screenshot_type png",
                "screenshot_quiet true", "wipetype 0" };
            for (var index = 0; index < batch.Length; index++)
            {
                var map = batch[index];
                if (index != 0) commands.Add("map " + map);
                commands.AddRange([$"wait {waitTics}", "echo " + CaptureMarker + map, "screenshot " + map]);
            }
            commands.AddRange(["wait 5", "quit"]);
            // Keep the command sequence on one line so console waits also order map changes.
            await File.WriteAllTextAsync(script, string.Join("; ", commands), cancellationToken).ConfigureAwait(false);
            var arguments = launchArguments.Concat(["-file", monitor, "-config", Path.Combine(directory, "capture.ini"), "-savedir", directory,
                "-window", "-width", "960", "-height", "540", "-nosound", "-nomusic", "-noautoload", "-noautoexec", "-exec", script,
                "+map", batch[0], "+i_pauseinbackground", "false", "+screenshot_dir", directory]).ToArray();

            void Collect()
            {
                foreach (var map in ConfirmedMaps(trace))
                {
                    if (!pending.Contains(map)) continue;
                    var png = Path.Combine(directory, map + ".png");
                    if (!File.Exists(png)) continue;
                    var target = ImagePath(destination, map)!;
                    try
                    {
                        // The engine cannot still be writing while this stream is open.
                        using var data = File.Open(png, FileMode.Open, FileAccess.Read, FileShare.Read);
                        using var bitmap = new Bitmap(data);
                        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                        try
                        {
                            SavePreview(bitmap, temporary);
                            File.Move(temporary, target, overwrite: true);
                        }
                        finally { File.Delete(temporary); }
                    }
                    catch (IOException) when (!File.Exists(target)) { continue; }
                    catch (ArgumentException) { continue; }
                    pending.Remove(map);
                    progress.Report(new(++completed, allNames.Length));
                }
            }

            var exitCode = await HiddenPreviewProcess.RunAsync(executable, arguments, directory, Collect,
                TimeSpan.FromSeconds(45 + batch.Length * (2 + waitTics / 35d)), cancellationToken).ConfigureAwait(false);
            Collect();
            if (exitCode != 0 && completed == 0)
                throw new InvalidOperationException($"UZDoom (exit code {exitCode}).");
            if (pending.Count == 0) break;
        }
        return new(completed, allNames.Length);
    }

    private static void WriteRenderMonitor(string path)
    {
        using var pack = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var mapInfo = new StreamWriter(pack.CreateEntry("zmapinfo").Open()))
            mapInfo.Write("GameInfo { AddEventHandlers = \"DL667MapPreviewFrame\" }");
        using var code = new StreamWriter(pack.CreateEntry("zscript").Open());
        code.Write($$"""
            version "4.0"
            class DL667MapPreviewFrame : StaticEventHandler
            {
                ui String lastMap;
                override void RenderOverlay(RenderEvent ev)
                {
                    if (level.MapName != lastMap)
                    {
                        lastMap = level.MapName;
                        Console.Printf("{{RenderMarker}}%s", lastMap);
                    }
                }
            }
            """);
    }

    private static void SavePreview(Bitmap bitmap, string path)
    {
        using var format = new EncoderParameters(1);
        format.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
        var codec = ImageCodecInfo.GetImageEncoders().First(encoder => encoder.FormatID == ImageFormat.Jpeg.Guid);
        // Some renderers return the framebuffer resolution instead of the requested window size.
        var scale = Math.Min(960d / bitmap.Width, 540d / bitmap.Height);
        if (scale >= 1)
        {
            bitmap.Save(path, codec, format);
            return;
        }
        using var resized = new Bitmap(Math.Max(1, (int)Math.Round(bitmap.Width * scale)),
            Math.Max(1, (int)Math.Round(bitmap.Height * scale)), PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(resized);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(bitmap, 0, 0, resized.Width, resized.Height);
        resized.Save(path, codec, format);
    }

    internal static IReadOnlySet<string> ConfirmedMaps(string trace)
    {
        var maps = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(trace)) return maps;
        using var stream = File.Open(trace, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        string? activeMap = null;
        bool rendered = false;
        while (reader.ReadLine() is { } line)
        {
            var separator = line.IndexOf(" - ", StringComparison.Ordinal);
            if (separator > 0 && IsMapName(line[..separator]))
            {
                activeMap = line[..separator].ToUpperInvariant();
                rendered = false;
            }
            if (activeMap is null) continue;
            if (line.StartsWith(RenderMarker, StringComparison.Ordinal))
                rendered = line.AsSpan(RenderMarker.Length).Equals(activeMap, StringComparison.OrdinalIgnoreCase);
            if (rendered && line.Equals(CaptureMarker + activeMap, StringComparison.Ordinal))
                maps.Add(activeMap);
        }
        return maps;
    }
}

internal static class HiddenPreviewProcess
{
    internal static async Task<uint> RunAsync(string executable, IReadOnlyList<string> arguments, string directory,
        Action observe, TimeSpan timeout, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var name = "DoomLauncherPreview" + Guid.NewGuid().ToString("N");
        var desktop = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = name, Flags = 0x80 };
            // These arguments are generated flags, validated map names and Windows paths.
            var command = new StringBuilder(string.Join(" ", arguments.Prepend(executable).Select(argument => $"\"{argument}\"")));
            if (!CreateProcessW(executable, command, IntPtr.Zero, IntPtr.Zero, false, 0x08000000,
                IntPtr.Zero, directory, ref startup, out var process))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(process.Thread);
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(timeout);
                uint wait;
                while ((wait = WaitForSingleObject(process.Handle, 0)) == 258)
                {
                    observe();
                    await Task.Delay(100, deadline.Token).ConfigureAwait(false);
                }
                if (wait != 0 || !GetExitCodeProcess(process.Handle, out var exitCode))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                return exitCode;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { throw new TimeoutException("UZDoom map preview capture timed out."); }
            finally
            {
                if (WaitForSingleObject(process.Handle, 0) == 258)
                {
                    TerminateProcess(process.Handle, 1);
                    WaitForSingleObject(process.Handle, 2000);
                }
                CloseHandle(process.Handle);
            }
        }
        finally { CloseDesktop(desktop); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public uint X, Y, Width, Height, XCount, YCount, Fill, Flags;
        public ushort ShowWindow, ReservedSize;
        public IntPtr ReservedBytes, StandardInput, StandardOutput, StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Handle, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateProcessW(string application, StringBuilder command, IntPtr processAttributes,
        IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string directory,
        ref StartupInfo startup, out ProcessInformation process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
