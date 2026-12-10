using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace IosDevSetup;

/// <summary>
/// Entry point: "iOSDevSetup.exe build" and the other commands run as a command-line client of the app
/// (<see cref="CommandLine"/>); a second start brings the running window forward instead of opening another.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (CommandLine.IsCommand(args)) return CommandLine.Run(args);

        // Already running (same data folder): show that window, with the folder if one was given.
        var folder = args.Length > 0 && Directory.Exists(args[0]) ? Path.GetFullPath(args[0]) : null;
        if (CommandLine.TrySend(folder != null ? "open\t" + folder : "activate")) return 0;
        App.StartFolder = folder;

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_1 =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }
}
