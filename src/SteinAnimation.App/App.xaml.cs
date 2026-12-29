using System.Windows;
using System.Windows.Threading;
using SteinAnimation.App.Services;
using SteinAnimation.App.ViewModels;
using SteinAnimation.App.Views;
using SteinAnimation.Engine;
using SteinAnimation.Platform.OsServices;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.App;

public partial class App : Application
{
    private SingleInstance? _instance;
    private AppController? _controller;
    private ThemeManager? _themes;
    private TrayIcon? _tray;
    private MainViewModel? _viewModel;
    private MainWindow? _window;
    private bool _trayHintShown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // --exit: close the running instance cleanly. --uninstall (used by the MSI): the same, plus
        // remove the "start with Windows" entry so nothing points at deleted files.
        var uninstall = HasArgument(e, "--uninstall");
        var exitRequested = uninstall || HasArgument(e, "--exit");
        _instance = new SingleInstance();
        if (exitRequested)
        {
            var exitLog = new FileLog(FileLog.DefaultDirectory);
            var released = _instance.RequestExitAndWait(TimeSpan.FromSeconds(10));
            exitLog.Write(LogLevel.Info, $"{(uninstall ? "--uninstall" : "--exit")}: running instance {(released ? "closed" : "did not close in time")}.");
            if (uninstall)
            {
                try
                {
                    var startup = new StartupRegistration();
                    var wasRegistered = startup.IsRegistered();
                    startup.Disable();
                    exitLog.Write(LogLevel.Info, $"--uninstall: start-with-Windows entry {(wasRegistered ? "removed" : "was not present")} (user {Environment.UserName}).");
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
                {
                    // Best effort: the uninstaller must not fail because of this.
                    exitLog.Write(LogLevel.Warning, $"--uninstall: could not remove the start-with-Windows entry: {ex.Message}");
                }
            }

            Shutdown();
            return;
        }

        if (!_instance.IsFirstInstance)
        {
            _instance.SignalFirstInstance();
            Shutdown();
            return;
        }

        // The settings window is simple 2D UI: rendering it on the CPU avoids a Direct3D device that
        // keeps ~65 MB of native memory alive even after the window closes (measured). The genie
        // effect itself is unaffected: DWM composes it on the GPU. STEIN_HARDWARE_UI=1 opts out.
        if (Environment.GetEnvironmentVariable("STEIN_HARDWARE_UI") != "1")
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }

        var log = new FileLog(FileLog.DefaultDirectory);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => OnFatal(args.ExceptionObject as Exception);
        log.Write(LogLevel.Info, $"Stein Animation {typeof(App).Assembly.GetName().Version} starting.");
        if (Environment.ProcessPath is { } program && PinnedShortcut.RepairIcons(PinnedShortcut.TaskbarFolder, program) is > 0 and var repaired)
        {
            log.Write(LogLevel.Info, $"Repaired the icon of {repaired} taskbar shortcut(s).");
        }

        _controller = new AppController(log);
        _themes = new ThemeManager();
        _themes.Apply(_controller.Settings.Theme);
        _controller.StartEngine();
        _viewModel = new MainViewModel(_controller, _themes);
        _tray = new TrayIcon(_controller, ShowMainWindow, ExitApplication);
        _instance.ListenForActivation(() => Dispatcher.BeginInvoke(ShowMainWindow));
        _instance.ListenForExit(() => Dispatcher.BeginInvoke(ExitApplication));

        var startInTray = e.Args.Any(a => string.Equals(a, StartupRegistration.TrayArgument, StringComparison.OrdinalIgnoreCase));
        if (!startInTray)
        {
            ShowMainWindow();
        }
        else
        {
            _trayHintShown = true;
        }
    }

    private static bool HasArgument(StartupEventArgs e, string name) =>
        e.Args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    private void ShowMainWindow()
    {
        if (_viewModel is null || _themes is null)
        {
            return;
        }

        if (_window is null)
        {
            _window = new MainWindow(_viewModel, _themes);
            _window.Closed += OnWindowClosed;
            _window.ExitRequested += (_, _) => ExitApplication();
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
        _viewModel.Activate();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        // The window is released (not hidden) so the app idles with as little memory as possible.
        _viewModel?.Deactivate();
        _window = null;
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            _tray?.ShowHint(
                "O Stein Animation continua ativo",
                "Ele fica na bandeja do sistema, ao lado do relógio. Use o ícone para abrir as configurações ou sair.");
        }

        // One-off compaction when the user closes the window, so the tray idle footprint is small.
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var info = GC.GetGCMemoryInfo();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        _controller?.Log.Write(LogLevel.Info, $"Window closed. Managed heap {info.HeapSizeBytes / 1048576.0:F1} MB, committed {info.TotalCommittedBytes / 1048576.0:F1} MB, private {process.PrivateMemorySize64 / 1048576.0:F1} MB.");
    }

    private void ExitApplication()
    {
        _window?.Close();
        Cleanup();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Logoff/shutdown: stop the engine and restore the system animation before the process is
        // terminated (the change was never written to the profile, but restore it anyway).
        _controller?.Log.Write(LogLevel.Info, $"Session ending ({e.ReasonSessionEnding}); shutting down.");
        Cleanup();
        base.OnSessionEnding(e);
    }

    private void Cleanup()
    {
        _tray?.Dispose();
        _tray = null;
        _viewModel?.Dispose();
        _viewModel = null;
        _controller?.Dispose(); // Stops the engine and restores Windows' own animation.
        _controller = null;
        _themes?.Dispose();
        _themes = null;
        _instance?.Dispose();
        _instance = null;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _controller?.Log.Write(LogLevel.Error, $"Unhandled UI exception: {e.Exception}");
        e.Handled = true;
        MessageBox.Show($"Ocorreu um erro inesperado e ele foi registrado no log.\n\n{e.Exception.Message}", "Stein Animation", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnFatal(Exception? ex)
    {
        _controller?.Log.Write(LogLevel.Error, $"Fatal: {ex}");
        _controller?.Engine.EmergencyRestore();
    }
}
