using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace IosDevSetup.Services;

/// <summary>Windows notifications (toasts) for results that arrive while the user is in another window,
/// such as the editor during a build. Clicking one brings the window back.</summary>
public static class Notifier
{
    private static bool _registered;

    /// <summary>Raised (on a background thread) when the user clicks a notification.</summary>
    public static event Action? Clicked;

    public static void Register()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, _) => Clicked?.Invoke();
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
        }
    }

    public static void Unregister()
    {
        if (!_registered) return;
        try { AppNotificationManager.Default.Unregister(); } catch { }
    }

    public static void Show(string title, string message)
    {
        if (!_registered || !State.Settings.Notifications) return;
        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .BuildNotification();
            notification.Tag = "result";
            notification.ExpiresOnReboot = true;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
        }
    }

    private static AppState State => AppState.Current;
}
