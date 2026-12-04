namespace DoomLauncher.WinUI.Services;

internal static class PortableInstallation
{
    // In a self-extracting publish AppContext.BaseDirectory contains the runtime,
    // while Environment.ProcessPath still points to the executable on the share.
    internal static string ProgramDirectory =>
        Environment.ProcessPath is { } exe &&
        Path.GetFileName(exe).Equals("DoomLauncher.WinUI.exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(exe)!
            : AppContext.BaseDirectory;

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
