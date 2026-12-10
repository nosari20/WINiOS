using System.Runtime.InteropServices;
using IosDevSetup.Models;
using IosDevSetup.Pages;
using IosDevSetup.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace IosDevSetup;

public sealed partial class MainWindow : Window
{
    // Pages are created once so running builds and logs keep their output when you switch pages.
    private readonly SetupPage _setup = new();
    private readonly DevicePage _device = new();
    private readonly BuildPage _build = new();
    private readonly LogPage _log = new();
    private readonly ScreenPage _screen = new();
    private readonly SettingsPage _settings = new();

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(1120 * scale), (int)(800 * scale)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(860 * scale);
            presenter.PreferredMinimumHeight = (int)(600 * scale);
        }
        CenterOnScreen();

        Header.Navigate = NavigateTo;
        Header.DeviceLog = _device.Log;
        Header.AccountLog = _settings.Log;
        Nav.SelectedItem = SetupItem;

        AppState.Current.StatusChanged += (_, _) => UpdateBadge();
        AppState.Current.RefreshingChanged += (_, _) =>
            TitleStatus.Text = AppState.Current.IsRefreshing ? "Checking..." : TitleStatus.Text;
        Closed += (_, _) =>
        {
            _log.StopLog();
            _screen.StopViewing();
            Services.UsbmuxBridge.Stop();
        };
        AppState.Current.Start(DispatcherQueue);
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void CenterOnScreen()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var size = AppWindow.Size;
        AppWindow.Move(new PointInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2));
    }

    private void UpdateBadge()
    {
        var todo = _setup.Steps.Count(s => s.State == StepState.Todo);
        SetupBadge.Value = todo;
        SetupBadge.Visibility = todo > 0 ? Visibility.Visible : Visibility.Collapsed;

        TitleStatus.Text = todo switch
        {
            0 => "",
            1 => "1 setup step to do",
            _ => $"{todo} setup steps to do",
        };
    }

    private void NavigateTo(string tag)
    {
        if (tag == "settings") { Nav.SelectedItem = Nav.SettingsItem; return; }
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag as string == tag) { Nav.SelectedItem = item; return; }
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        PageHost.Content = args.IsSettingsSelected ? _settings
            : (args.SelectedItem as NavigationViewItem)?.Tag switch
            {
                "device" => _device,
                "build" => _build,
                "log" => _log,
                "screen" => _screen,
                _ => _setup,
            };
    }
}
