using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Controls;

/// <summary>The toolbar's Apple ID: who signs the apps, with sign-in and sign-out. The password is
/// typed in the sign-in dialog and goes to xtool on stdin only (see XtoolLogin).</summary>
public sealed partial class AccountMenu : UserControl
{
    private bool _busy;

    /// <summary>Opens a view: "environment".</summary>
    public Action<string>? Navigate { get; set; }

    /// <summary>A narrow window: the icon only (the name is in the tooltip).</summary>
    public bool Compact
    {
        get => AccountTitle.Visibility == Visibility.Collapsed;
        set => AccountTitle.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>An action failed: title, message.</summary>
    public event Action<string, string>? Failed;

    private static AppState State => AppState.Current;
    private static Action<string> Log => Output.To(Output.General);

    public AccountMenu()
    {
        InitializeComponent();
        State.StatusChanged += (_, _) => Update();
        Update();
    }

    private void Update()
    {
        if (_busy) return;
        var s = State.Status;
        (string title, string menuTitle, string detail) = s switch
        {
            null => ("Apple ID", "Apple ID", "Checking..."),
            { Xtool: null } => ("Apple ID", "Apple ID unavailable", "Needs the build tools: see the Environment checklist."),
            { SignedIn: true } => (s.AuthField("Apple ID") ?? "Apple ID", s.AuthField("Apple ID") ?? "Signed in", DetailText(s)),
            _ => ("Apple ID", "Signed out", "Sign in to install apps on your device. A free Apple ID works; " +
                                            "apps it signs keep opening for 7 days, then run them again."),
        };
        AccountTitle.Text = title;
        MenuTitle.Text = menuTitle;
        MenuDetail.Text = detail;
        ToolTipService.SetToolTip(AccountButton, detail);
        var signedOut = s is { Xtool: not null, SignedIn: false };
        SignInButton.Visibility = signedOut ? Visibility.Visible : Visibility.Collapsed;
        AccountButton.Visibility = signedOut ? Visibility.Collapsed : Visibility.Visible;
        AccountButton.IsEnabled = true;
        SignInButton.IsEnabled = true;
        MenuSignIn.IsEnabled = s?.Xtool != null;
        MenuSignInText.Text = s?.SignedIn == true ? "Sign in with another Apple ID" : "Sign in";
        MenuSignOut.IsEnabled = s?.SignedIn == true;
    }

    private static string DetailText(EnvStatus s)
    {
        var parts = new List<string> { "Signed in: apps are signed with this Apple ID." };
        if (s.AuthField("Team ID") is { } team) parts.Add("Team " + team + ".");
        if (s.AuthField("Token expiry") is { } expiry) parts.Add("Session until " + expiry.Split(',')[0] + ".");
        return string.Join(" ", parts);
    }

    private async Task Run(Func<Task> work)
    {
        if (_busy) return;
        _busy = true;
        Menu.Hide();
        AccountBusy.IsActive = true;
        AccountButton.IsEnabled = false;
        SignInButton.IsEnabled = false;
        try { await work(); }
        catch (Exception ex) { Failed?.Invoke("Apple ID", ex.Message); }
        finally
        {
            AccountBusy.IsActive = false;
            _busy = false;
            Update();
        }
    }

    /// <summary>Shows the sign-in dialog. True once signed in.</summary>
    public async Task<bool> SignInAsync()
    {
        var ok = false;
        await Run(async () => ok = await Dialogs.SignInDialog.RunAsync(XamlRoot, Log));
        return ok;
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e) => await SignInAsync();

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        Menu.Hide();
        if (!await Ui.ConfirmAsync(XamlRoot, "Sign out",
                "xtool forgets this Apple ID's session. Apps already on your device keep working until their profile expires.",
                "Sign out")) return;
        await Run(async () =>
        {
            await Actions.SignOutAsync(Log);
            await State.RefreshNowAsync();
        });
    }
}
