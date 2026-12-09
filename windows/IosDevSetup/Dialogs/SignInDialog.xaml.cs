using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace IosDevSetup.Dialogs;

/// <summary>
/// Signs in to Apple Developer Services with xtool's password mode, answering xtool's
/// questions (Apple ID, password, two-factor code, team) from this dialog.
/// </summary>
public sealed partial class SignInDialog : ContentDialog
{
    private enum Stage { Credentials, Working, Code, Team }

    private Stage _stage;
    private bool _closed;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<string?>? _code;
    private TaskCompletionSource<int?>? _team;
    private IReadOnlyList<AppleTeam> _teams = [];
    private Action<string>? _log;

    private bool SignedIn { get; set; }
    private string? Summary { get; set; }
    private bool WantsKey { get; set; }

    private static AppSettings Settings => AppState.Current.Settings;

    public SignInDialog()
    {
        InitializeComponent();
        AppleIdBox.Text = Settings.AppleId;
        PrimaryButtonClick += (_, args) => { args.Cancel = true; Advance(); };
        Closing += OnClosing;
        Opened += (_, _) =>
            (AppleIdBox.Text.Length == 0 ? (Control)AppleIdBox : PasswordInput).Focus(FocusState.Programmatic);
        Show(Stage.Credentials);
    }

    /// <summary>Shows the dialog. Returns true once xtool has saved a sign-in.</summary>
    public static async Task<bool> RunAsync(XamlRoot root, Action<string>? log = null)
    {
        var dialog = new SignInDialog { XamlRoot = root, _log = log };
        await dialog.ShowAsync();
        if (dialog.WantsKey)
        {
            Actions.SignIn(log ?? (_ => { }), "key");
            log?.Invoke("Answer xtool's questions in the terminal window, then click \"Check again\".");
            return false;
        }
        if (!dialog.SignedIn) return false;
        log?.Invoke("Signed in. " + dialog.Summary);
        await AppState.Current.RefreshNowAsync();
        return true;
    }

    private void Show(Stage stage)
    {
        _stage = stage;
        CredentialsPanel.Visibility = stage == Stage.Credentials ? Visibility.Visible : Visibility.Collapsed;
        WorkingPanel.Visibility = stage == Stage.Working ? Visibility.Visible : Visibility.Collapsed;
        CodePanel.Visibility = stage == Stage.Code ? Visibility.Visible : Visibility.Collapsed;
        TeamPanel.Visibility = stage == Stage.Team ? Visibility.Visible : Visibility.Collapsed;
        IsPrimaryButtonEnabled = stage != Stage.Working;
        PrimaryButtonText = stage switch
        {
            Stage.Code => "Verify",
            Stage.Team => "Continue",
            Stage.Working => PrimaryButtonText,
            _ => "Sign in",
        };
    }

    private void ShowError(string message, string? details = null)
    {
        ErrorBar.Message = message;
        ErrorBar.ActionButton = null;
        if (details != null)
        {
            var copy = new Button { Content = "Copy details" };
            copy.Click += (_, _) =>
            {
                var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(details);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                copy.Content = "Copied";
            };
            ErrorBar.ActionButton = copy;
        }
        ErrorBar.IsOpen = true;
    }

    private void Advance()
    {
        switch (_stage)
        {
            case Stage.Credentials:
                var appleId = AppleIdBox.Text.Trim();
                if (!appleId.Contains('@') || PasswordInput.Password.Length == 0)
                {
                    ShowError("Enter your Apple ID (an e-mail address) and its password.");
                    return;
                }
                StartLogin(appleId, PasswordInput.Password);
                break;

            case Stage.Code:
                var code = new string(CodeBox.Text.Where(char.IsDigit).ToArray());
                if (code.Length != 6)
                {
                    ShowError("The code has 6 digits.");
                    return;
                }
                ErrorBar.IsOpen = false;
                Show(Stage.Working);
                WorkingText.Text = "Checking the code...";
                _code?.TrySetResult(code);
                break;

            case Stage.Team:
                if (TeamList.SelectedIndex < 0) return;
                Show(Stage.Working);
                WorkingText.Text = "Saving the sign-in...";
                _team?.TrySetResult(_teams[TeamList.SelectedIndex].Index);
                break;
        }
    }

    private async void StartLogin(string appleId, string password)
    {
        ErrorBar.IsOpen = false;
        Settings.AppleId = appleId;
        Settings.Save();
        Show(Stage.Working);
        WorkingText.Text = "Starting xtool...";
        _cts = new CancellationTokenSource();

        var login = new XtoolLogin
        {
            Progress = text => WorkingText.Text = text,
            AskCode = warning =>
            {
                CodeWarning.Message = warning ?? "";
                CodeWarning.IsOpen = warning != null;
                CodeBox.Text = "";
                Show(Stage.Code);
                CodeBox.Focus(FocusState.Programmatic);
                _code = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                return _code.Task;
            },
            AskTeam = teams =>
            {
                _teams = teams;
                TeamList.Items.Clear();
                foreach (var team in teams) TeamList.Items.Add($"{team.Name} ({team.Id})");
                TeamList.SelectedIndex = 0;
                Show(Stage.Team);
                _team = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
                return _team.Task;
            },
        };

        LoginResult result;
        try
        {
            // Runs on the UI thread: everything inside awaits I/O, and the callbacks above touch the UI.
            result = await login.RunAsync(Settings.Distro, appleId, password, _cts.Token);
        }
        catch (Exception ex)
        {
            result = new LoginResult(false, ex.Message, null);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
        }

        if (_closed) return;
        if (result.Ok)
        {
            SignedIn = true;
            Summary = result.Summary;
            _closed = true;
            Hide();
            return;
        }
        Show(Stage.Credentials);
        if (result.Error != null)
        {
            ShowError(result.Error, result.Details);
            _log?.Invoke($"Sign-in failed {DateTime.Now:HH:mm:ss}: {result.Details ?? result.Error}");
        }
        PasswordInput.Focus(FocusState.Programmatic);
    }

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        _closed = true;
        _cts?.Cancel();
        _code?.TrySetResult(null);
        _team?.TrySetResult(null);
    }

    private void Box_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        if (ReferenceEquals(sender, AppleIdBox)) PasswordInput.Focus(FocusState.Keyboard);
        else Advance();
    }

    private void KeyLink_Click(object sender, RoutedEventArgs e)
    {
        WantsKey = true;
        _closed = true;
        Hide();
    }
}
