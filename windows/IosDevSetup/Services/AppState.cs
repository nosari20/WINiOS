using IosDevSetup.Models;
using Microsoft.UI.Dispatching;

namespace IosDevSetup.Services;

/// <summary>App-wide state: settings and the latest status, refreshed every 20 seconds.
/// Call members from the UI thread; events are raised on the UI thread.</summary>
public sealed class AppState
{
    public static AppState Current { get; } = new();

    public AppSettings Settings { get; } = AppSettings.Load();
    public EnvStatus? Status { get; private set; }
    public bool IsRefreshing { get; private set; }
    public string? LastError { get; private set; }

    public event EventHandler? StatusChanged;
    public event EventHandler? RefreshingChanged;

    private DispatcherQueueTimer? _timer;
    private Task? _refresh;

    public void Start(DispatcherQueue dispatcher)
    {
        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(20);
        _timer.Tick += (_, _) => Guarded.Run(() => _ = RefreshAsync());
        _timer.Start();
        _ = RefreshAsync();
    }

    /// <summary>Starts a status check, or returns the one already running.</summary>
    public Task RefreshAsync()
    {
        if (_refresh is { IsCompleted: false }) return _refresh;
        _refresh = RefreshCoreAsync();
        return _refresh;
    }

    /// <summary>Waits for any running check, then runs a fresh one.</summary>
    public async Task RefreshNowAsync()
    {
        if (_refresh is { IsCompleted: false }) await _refresh;
        await RefreshAsync();
    }

    private async Task RefreshCoreAsync()
    {
        IsRefreshing = true;
        RefreshingChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            // WSL reaches the device through the bridge; (re)start it before looking.
            if (Status is null || (Status.DistroPresent && Status.PythonInstalled && Status.AppleServiceInstalled))
            {
                UsbmuxBridge.EnsureRunning(Settings.Distro);
                await UsbmuxBridge.WaitReadyAsync(TimeSpan.FromSeconds(8));
            }
            Status = await StatusService.CollectAsync(Settings);
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            IsRefreshing = false;
            RefreshingChanged?.Invoke(this, EventArgs.Empty);
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
