using System.Windows;
using System.Windows.Threading;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Settings;
using DriverSuite.Windows;
using DriverSuite.Windows.Elevation;

namespace DriverSuite.App;

public partial class App : Application
{
    private AppLog? _log;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var paths = new AppPaths();
        paths.EnsureCreated();

        // Erhöhter Hilfsprozess für Installationen: keine Oberfläche.
        if (e.Args.Length > 0 && e.Args[0] == ElevatedAgent.AgentArgument)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var code = Task.Run(() => ElevatedAgent.AgentMainAsync(e.Args, paths.Logs)).GetAwaiter().GetResult();
            Shutdown(code);
            return;
        }

        _log = new AppLog(paths.Logs);
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            _log.Error(LogCategory.General, "Unbehandelter Fehler", args.ExceptionObject?.ToString());
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _log.Error(LogCategory.General, "Unbeobachteter Aufgabenfehler", args.Exception.ToString());
            args.SetObserved();
        };

        _log.Info(LogCategory.General, $"DriverSuite gestartet ({(paths.IsPortable ? "portabel" : "installiert")}), Daten: {paths.DataRoot}");
        var settings = AppSettings.Load(paths.SettingsFile);
        ThemeManager.Apply(settings.Theme);
        var service = new DriverUpdateService(paths, settings, _log);
        var vm = new ViewModels.MainViewModel(service);
        var window = new MainWindow { DataContext = vm };
        MainWindow = window;
        window.Show();
        vm.OnStarted();
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log?.Error(LogCategory.General, "Unerwarteter Fehler in der Oberfläche", e.Exception.ToString());
        MessageBox.Show($"Es ist ein unerwarteter Fehler aufgetreten:\n\n{e.Exception.Message}\n\nDie Anwendung läuft weiter. Details stehen im Protokoll.",
            "DriverSuite", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
