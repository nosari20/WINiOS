using IosDevSetup.Controls;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

/// <summary>Live view and control of the device screen (iOS 27 or later): the shared <see cref="DeviceScreenView"/>,
/// which says why when the device or the PC can't show it.</summary>
public sealed partial class ScreenPage : Page
{
    /// <summary>Runs a window command ("run", "view:device"...): one home per command.</summary>
    public Action<string>? Execute { get; set; }

    /// <summary>The page is in a window of its own (View > Screen in a window).</summary>
    public bool PoppedOut
    {
        get => _poppedOut;
        set
        {
            _poppedOut = value;
            // The window has its own title bar: no heading or description, a tighter margin.
            Heading.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            Layout.Padding = value ? new Thickness(12, 0, 12, 12) : new Thickness(32, 20, 32, 24);
        }
    }

    private bool _poppedOut;

    public ScreenPage()
    {
        InitializeComponent();
        Remote.CanPopOut = true;
        Remote.RunCommand = c => { Execute?.Invoke(c); return true; };
    }

    /// <summary>The app's shortcuts for the live control (the host's <c>Keybindings.ForScreen()</c>).</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> RemoteKeys { set => Remote.Keys = value; }

    /// <summary>True while the page is in the main window (the live control offers "Open in its own window"), false in the pop-out.</summary>
    public bool RemoteCanPopOut { set => Remote.CanPopOut = value; }

    /// <summary>The host shows the page (true) or doesn't (false). The live control only runs while shown, and the host
    /// sets false before moving the page to another window so its WebView2 goes through about:blank.</summary>
    public void SetShown(bool shown) => Remote.Active = shown;
}
