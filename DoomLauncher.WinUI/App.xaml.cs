using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace DoomLauncher.WinUI;

public partial class App : Application
{
    private Window? _window;
    private SplashWindow? _splashWindow;
    private InstallationLease? _installationLease;
    private readonly IdGamesBrowser _idGamesBrowser;
    private readonly Stopwatch? _startupClock;
    internal ConcurrentDictionary<string, double> StartupTimings { get; } = new();

    public App()
    {
        if (Environment.GetCommandLineArgs().Contains("--ui-startup-test", StringComparer.Ordinal))
            _startupClock = Stopwatch.StartNew();
        IsDebugMode = Environment.GetCommandLineArgs()
            .Skip(1)
            .Any(argument => argument.Equals(
                "--debug",
                StringComparison.OrdinalIgnoreCase));
        UnhandledException += App_UnhandledException;
        InitializeComponent();

        var databaseLocator = new DoomLauncherDatabaseLocator();
        Localization = new UiLocalization();
        LibraryCatalog = new SqliteLibraryCatalog(databaseLocator, Localization);
        LaunchOptionsCatalog = new SqliteLaunchOptionsCatalog(databaseLocator, Localization);
        LaunchService = new NativeGameLaunchService(
            databaseLocator,
            new SystemProcessStarter());
        NativeLibraryService = new SqliteNativeLibraryService(databaseLocator);
        LibraryFeatures = new LibraryFeatureStore(databaseLocator);
        ObsidianService = new ObsidianService(
            databaseLocator,
            NativeLibraryService);
        MigrationService = new LegacyInstallationMigrationService(databaseLocator);
        FirstSetupService = new FirstSetupService(
            databaseLocator,
            NativeLibraryService,
            Localization,
            ObsidianService);
        _idGamesBrowser = new IdGamesBrowser(() => _window, Localization);
        IdGamesService = new IdGamesService(databaseLocator, new HttpClient(), _idGamesBrowser.GetJsonAsync);
        UserLibraryStateStore = new JsonUserLibraryStateStore();
    }

    internal ILibraryCatalog LibraryCatalog { get; }
    internal ILaunchOptionsCatalog LaunchOptionsCatalog { get; }
    internal NativeGameLaunchService LaunchService { get; }
    internal SqliteNativeLibraryService NativeLibraryService { get; }
    internal LibraryFeatureStore LibraryFeatures { get; }
    internal IObsidianService ObsidianService { get; }
    internal ILegacyInstallationMigrationService MigrationService { get; }
    internal IFirstSetupService FirstSetupService { get; }
    internal IdGamesService IdGamesService { get; }
    internal IUserLibraryStateStore UserLibraryStateStore { get; }
    internal UiLocalization Localization { get; }
    internal bool IsDebugMode { get; }
    internal UserLibraryState InitialUserState { get; private set; } =
        UserLibraryState.Empty;
    internal Window? MainWindow => _window;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _splashWindow = new SplashWindow();
            _splashWindow.Activate();
            MarkStartup("splash");
            var prepared = await Task.Run(async () =>
            {
                var databasePath = Environment.GetEnvironmentVariable(DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable);
                if (string.IsNullOrWhiteSpace(databasePath))
                {
                    try { databasePath = new DoomLauncherDatabaseLocator().FindDatabase(); }
                    catch (FileNotFoundException)
                    {
                        databasePath = Path.Combine(PortableInstallation.Root, DoomLauncherDatabaseLocator.DatabaseFileName);
                    }
                }
                _installationLease = InstallationLease.Acquire(databasePath);
                MarkStartup("lease");
                return await UserLibraryStateStore.LoadAsync(CancellationToken.None);
            });
            MarkStartup("state");
            InitialUserState = prepared;
            Localization.SetLanguage(InitialUserState.Language);
            ReportStartupProgress(20);
            using var cancellation = new CancellationTokenSource();
            var library = Task.Run(() => StartupLibrary.PrepareAsync(this, cancellation.Token), cancellation.Token);
            try
            {
                var main = new MainWindow();
                _window = main;
                main.Closed += (_, _) => _idGamesBrowser.Dispose();
                using var unloaded = main.Page.LoadToken.Register(cancellation.Cancel);
                MarkStartup("window-created");
                await main.Page.ApplyStartupPreferencesAsync();
                await main.PrepareStartupWindowAsync();
                MarkStartup("window-layout");
                ReportStartupProgress(35);
                await main.Page.InitializeStartupAsync(library);
            }
            catch
            {
                // Finish any outstanding file or database work before releasing the installation lease.
                cancellation.Cancel();
                try { await library; }
                catch (Exception ex) { Debug.WriteLine(ex); }
                throw;
            }
            await PresentStartupWindowAsync();
            MarkStartup("window-visible");
        }
        catch (OperationCanceledException) when (_window is MainWindow main && main.Page.StartupCancelled)
        {
            _splashWindow?.Close();
            _splashWindow = null;
            _installationLease?.Dispose();
            _installationLease = null;
            return;
        }
        catch (Exception exception)
        {
            _ = Task.Run(() => WriteDiagnostic(exception));
            _installationLease?.Dispose();
            _installationLease = null;
            var previousWindow = _window;
            _window = new Window { Title = "Doom Launcher 667" };
            var panel = new Microsoft.UI.Xaml.Controls.StackPanel { Spacing = 16, Padding = new Thickness(32) };
            panel.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock { Text = exception.Message, TextWrapping = TextWrapping.Wrap });
            var close = new Microsoft.UI.Xaml.Controls.Button { Content = Localization.Get("Close") };
            close.Click += (_, _) => _window.Close();
            panel.Children.Add(close);
            _window.Content = panel;
            _window.Activate();
            _splashWindow?.Close();
            _splashWindow = null;
            previousWindow?.Close();
        }
        if (_window is MainWindow initialized)
            await initialized.Page.RunAfterStartupAsync();
    }

    internal void ReportStartupProgress(int progress) => _splashWindow?.ReportProgress(progress);

    internal void MarkStartup(string stage)
    {
        if (_startupClock is not null)
            StartupTimings[stage] = _startupClock.Elapsed.TotalMilliseconds;
    }

    internal async Task PresentStartupWindowAsync(bool interactiveSetup = false)
    {
        if (_splashWindow is null || _window is not MainWindow main)
            return;

        main.Page.UpdateLayout();
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var frames = 0;
        void OnRendering(object? sender, object args)
        {
            if (++frames == 2)
                rendered.TrySetResult();
        }
        CompositionTarget.Rendering += OnRendering;
        try
        {
            // An occluded or disconnected desktop can throttle compositor callbacks.
            await Task.WhenAny(rendered.Task, Task.Delay(500));
        }
        finally { CompositionTarget.Rendering -= OnRendering; }
        if (!interactiveSetup)
            ReportStartupProgress(100);
        main.PresentStartupWindow();
        _splashWindow.Close();
        _splashWindow = null;
    }

    private static void App_UnhandledException(
        object sender,
        Microsoft.UI.Xaml.UnhandledExceptionEventArgs args)
    {
        WriteDiagnostic(args.Exception);
    }

    private static void WriteDiagnostic(Exception exception)
    {
        try
        {
            var configuredPath = Environment.GetEnvironmentVariable(
                "DOOMLAUNCHER_DIAGNOSTIC_LOG");
            var logPath = string.IsNullOrWhiteSpace(configuredPath)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DoomLauncher.WinUI",
                    "Logs",
                    "crash.log")
                : Path.GetFullPath(configuredPath);
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            File.AppendAllText(
                logPath,
                $"[{DateTimeOffset.Now:O}]{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Preserve the original exception when diagnostics cannot be written.
        }
    }

}
