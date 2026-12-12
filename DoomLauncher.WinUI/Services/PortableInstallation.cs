namespace DoomLauncher.WinUI.Services;

internal static class PortableInstallation
{
    internal static bool IsPathWithin(string path, string directory)
    {
        var fullPath = Path.GetFullPath(path).TrimEnd('\\', '/');
        var fullDirectory = Path.GetFullPath(directory).TrimEnd('\\', '/');
        return fullPath.Equals(fullDirectory, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(
                fullDirectory + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
    }

    internal static string ResolveDataDirectory(string root, string configuredPath)
    {
        var path = Environment.ExpandEnvironmentVariables(configuredPath);
        return Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(root, path));
    }

    // In a self-extracting publish AppContext.BaseDirectory contains the runtime,
    // while Environment.ProcessPath still points to the executable on the share.
    internal static string ProgramDirectory
    {
        get
        {
            if (Environment.ProcessPath is not { } exe ||
                !Path.GetFileName(exe).Equals("DoomLauncher.WinUI.exe", StringComparison.OrdinalIgnoreCase))
                return AppContext.BaseDirectory;

            var directory = new DirectoryInfo(Path.GetDirectoryName(exe)!);
            return directory.Name.Equals("Runtime", StringComparison.OrdinalIgnoreCase) &&
                directory.Parent is { } winUi && winUi.Name.Equals("WinUI", StringComparison.OrdinalIgnoreCase)
                    ? winUi.FullName : directory.FullName;
        }
    }

    internal static string Root
    {
        get
        {
            var database = Environment.GetEnvironmentVariable(DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(database))
                return Path.GetDirectoryName(Path.GetFullPath(Environment.ExpandEnvironmentVariables(database.Trim().Trim('"'))))!;

            var directory = new DirectoryInfo(ProgramDirectory);
            return directory.Name.Equals("WinUI", StringComparison.OrdinalIgnoreCase) && directory.Parent is { } parent
                ? parent.FullName : directory.FullName;
        }
    }
}
