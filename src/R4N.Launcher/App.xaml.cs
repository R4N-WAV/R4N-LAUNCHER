using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Manager;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Prompts;
using R4N.Launcher.Core.Trust;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Core.Versioning;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher;

public partial class App : Application
{
    // a crash before the log exists (for example while the theme loads) still leaves a trace
    static App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "R4N", "Launcher", "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "crash.log"), $"{DateTimeOffset.UtcNow:u} {e.ExceptionObject}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        };
    }

    private const string InstanceName = "R4N.Launcher.SingleInstance";
    private Mutex? _single;
    private EventWaitHandle? _activate;
    private static Log _log = Log.Null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // one launcher per user session: a second start brings the first window forward and exits
        _single = new Mutex(true, InstanceName, out var first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(InstanceName + ".Activate").Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Activate");
        ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (MainWindow is null) return;
            if (MainWindow.WindowState == WindowState.Minimized) MainWindow.WindowState = WindowState.Normal;
            MainWindow.Activate();
        }), null, Timeout.Infinite, false);

        var paths = new AppPaths(Environment.GetEnvironmentVariable("R4N_LAUNCHER_DATA") is { Length: > 0 } d ? d : null);
        _log = new Log(paths.Logs);
        DispatcherUnhandledException += (_, ex) => { ReportUnexpected(ex.Exception); ex.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => _log.Error("unhandled", ex.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ex) => { _log.Error("unobserved task", ex.Exception); ex.SetObserved(); };

        var settings = Settings.Load(paths.SettingsFile);
        var http = new SafeHttp();
        var catalog = new CatalogService(http, paths.CatalogCache, new SigstoreVerifier(SigstoreTrustRoot.Embedded()), SignerPolicy.R4NCatalog,
                                         feedUri: Environment.GetEnvironmentVariable("R4N_CATALOG_URL") is { Length: > 0 } u ? new Uri(u) : null, log: _log);
        var locations = new WindowsVst3Locations(() => settings.CustomVst3Folders);
        var detector = new Detector(new WindowsUninstallRegistry(), locations);
        var system = new WindowsSystemInfo();
        var packages = new PackageStore(paths.Packages, http, system, _log);
        var machineReceipts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "R4N", "Launcher", "receipts");
        var receipts = new ReceiptStore(paths.Receipts, machineReceipts);
        var engine = new OperationEngine(packages, detector, new WindowsInstallerRunner(), new RestartManagerLockInspector(), system,
                                         receipts, new Journal(paths.JournalFile), paths, _log);
        var version = SemVersion.Parse(typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
        PromptsViewModel? prompts = null;
        string? promptsError = null;
        try { prompts = new PromptsViewModel(new PromptStore(paths.PromptsDatabase)); }
        catch (Exception ex)
        {
            // never fall back to a throwaway library: writing there would lose the producer's prompts
            _log.Error("prompt library", ex);
            promptsError = $"Your prompt library could not be opened: {ex.Message}\n\nIt is in {paths.PromptsDatabase}; nothing was changed.";
        }

        var history = new ReleaseHistoryStore(Path.Combine(paths.Root, "release-history.json"));
        var images = new ImageLoader(http, paths.Images);
        var pages = new PresentationLibrary(images, http, Path.Combine(paths.Root, "media"));
        var plugins = new PluginsViewModel(catalog, detector, engine, packages, receipts, history, images, pages, settings, paths, _log,
                                           version, system.WindowsBuild);
        var pluginFolders = new WindowsPluginFolders(locations, () => settings.CustomVst2Folders, () => settings.FlStudioDatabaseFolder);
        var removal = new PluginRemovalService(new WindowsRecycleBinRemover(new WindowsInstallerRunner()), new RestartManagerLockInspector(), _log);
        var manager = new PluginManagerViewModel(pluginFolders, removal, settings, paths, _log);
        var window = new MainWindow(new MainViewModel(plugins, prompts, promptsError, manager, settings, paths, version));
        MainWindow = window;
        window.Show();
        _log.Info($"R4N Launcher {version} started on Windows build {system.WindowsBuild}");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activate?.Dispose();
        if (_single is not null) { try { _single.ReleaseMutex(); } catch (ApplicationException) { } _single.Dispose(); }
        base.OnExit(e);
    }

    public static void ReportUnexpected(Exception ex)
    {
        _log.Error("unexpected", ex);
        Dialogs.Info("Something went wrong", $"{ex.Message}\n\nNothing else was changed. Details are in the launcher log.");
    }

    public static void OpenUrl(string? url)
    {
        if (url is null || !CatalogValidator.IsAllowedUrl(url)) return;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
