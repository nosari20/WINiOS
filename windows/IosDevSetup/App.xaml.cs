using IosDevSetup.Services;
using Microsoft.UI.Xaml;

namespace IosDevSetup;

public partial class App : Application
{
    public static MainWindow? MainWindow { get; private set; }

    /// <summary>A folder given on the command line, opened at start.</summary>
    public static string? StartFolder { get; set; }

    /// <summary>Handle of the main window, for pickers.</summary>
    public static nint WindowHandle =>
        MainWindow == null ? 0 : WinRT.Interop.WindowNative.GetWindowHandle(MainWindow);

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => { LogCrash(e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { LogCrash(e.Exception); e.SetObserved(); };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Notifier.Register();
            MainWindow = new MainWindow();
            MainWindow.Activate();
            MainWindow.OnShown();
            if (StartFolder != null) _ = MainWindow.OpenFromCommandLineAsync(StartFolder);
        }
        catch (Exception ex)
        {
            LogCrash(ex);
            throw;
        }
    }

    /// <summary>Appends an error to %LOCALAPPDATA%\iOSDevSetup\errors.log.</summary>
    public static void LogCrash(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            File.AppendAllText(Path.Combine(AppSettings.DataDir, "errors.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex}\n\n");
        }
        catch { }
    }
}
