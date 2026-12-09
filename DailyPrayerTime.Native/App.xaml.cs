using System.Windows;

namespace DailyPrayerTime.Native
{
    public partial class App : System.Windows.Application
    {
        protected override async void OnStartup(StartupEventArgs e)
        {
            SettingsManager.Load();
            DailyPrayerTime.Native.Helpers.ThemeHelper.ApplyTheme();
            LocalizationManager.Instance.SetLanguage(SettingsManager.Current.Language);
            // Text direction (Arabic) and native digits (Bangla) for every window: main window, popups, overlay.
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((s, _) => { if (s is Window w) LocalizationManager.Instance.ApplyToWindow(w); }));
            AudioLogger.Log("Application started");
            
            this.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            
            this.DispatcherUnhandledException += (s, args) =>
            {
                AudioLogger.Log($"UNHANDLED DISPATCHER EXCEPTION: {args.Exception}");
                System.Console.WriteLine(args.Exception.ToString());
                System.Windows.MessageBox.Show(
                    string.Format(LocalizationManager.Instance.GetString("Msg_AppErrorGeneral"), args.Exception.ToString()), 
                    LocalizationManager.Instance.GetString("Title_AppCrash"), 
                    System.Windows.MessageBoxButton.OK, 
                    System.Windows.MessageBoxImage.Error);
                args.Handled = true; // Prevents the app from crashing completely
            };

            System.AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is System.Exception ex)
                {
                    AudioLogger.Log($"UNHANDLED APPDOMAIN EXCEPTION: {ex}");
                }
            };

            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, args) =>
            {
                AudioLogger.Log($"UNOBSERVED TASK EXCEPTION: {args.Exception}");
                args.SetObserved();
            };

            base.OnStartup(e);

            bool isSilent = false;
            foreach (var arg in e.Args)
            {
                if (arg.Equals("-silent", System.StringComparison.OrdinalIgnoreCase) || 
                    arg.Equals("--silent", System.StringComparison.OrdinalIgnoreCase))
                {
                    isSilent = true;
                    break;
                }
            }

            if (!isSilent)
            {
                var loader = new LoaderWindow();
                loader.Show();

                // Artificial delay to show branding and support links
                await System.Threading.Tasks.Task.Delay(3000);

                var mainWindow = new MainWindow();
                // The loader was created first, so it became Application.MainWindow; point it at the
                // real main window (views look it up through Application.Current.MainWindow).
                MainWindow = mainWindow;
                mainWindow.Show();
                loader.Close();
            }
            else
            {
                // Background start doesn't show loader
                MainWindow = new MainWindow();
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (SettingsManager.Current.AutoInstallUpdates)
            {
                UpdateService.InstallUpdate();
            }
            base.OnExit(e);
        }
    }
}
