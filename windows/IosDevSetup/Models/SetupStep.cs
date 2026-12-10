using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace IosDevSetup.Models;

public enum StepState { Checking, Ok, Todo, Warn, Info, Waiting }

public enum StepKey
{
    Wsl, Toolchain, AppleService, Xip, Sdk,
    SignIn, Device, DeveloperMode, FirstApp,
}

/// <summary>One row of the setup checklist. Updated on the UI thread.</summary>
public sealed partial class SetupStep : INotifyPropertyChanged
{
    public SetupStep(StepKey key, string title, string description)
    {
        Key = key;
        Title = title;
        Description = description;
    }

    public StepKey Key { get; }
    public string Title { get; }
    public string Description { get; }

    private StepState _state = StepState.Checking;
    public StepState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            OnPropertyChanged(nameof(Glyph));
            OnPropertyChanged(nameof(IconBrush));
            OnPropertyChanged(nameof(ActionStyle));
        }
    }

    private string _detail = "Checking...";
    public string Detail { get => _detail; set => Set(ref _detail, value); }

    private string? _actionText;
    public string? ActionText
    {
        get => _actionText;
        set { if (Set(ref _actionText, value)) OnPropertyChanged(nameof(ActionVisibility)); }
    }

    private string? _secondaryText;
    public string? SecondaryText
    {
        get => _secondaryText;
        set { if (Set(ref _secondaryText, value)) OnPropertyChanged(nameof(SecondaryVisibility)); }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set { if (Set(ref _isBusy, value)) OnPropertyChanged(nameof(IsIdle)); }
    }

    public bool IsIdle => !_isBusy;
    public Visibility ActionVisibility => string.IsNullOrEmpty(_actionText) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility SecondaryVisibility => string.IsNullOrEmpty(_secondaryText) ? Visibility.Collapsed : Visibility.Visible;

    public string Glyph => _state switch
    {
        StepState.Ok => "",      // Completed
        StepState.Todo => "",    // Error (circle with !)
        StepState.Warn => "",    // Warning
        StepState.Info => "",    // Info
        _ => "",                 // Stopwatch
    };

    public Brush IconBrush => Resource<Brush>(_state switch
    {
        StepState.Ok => "SystemFillColorSuccessBrush",
        StepState.Todo => "SystemFillColorCriticalBrush",
        StepState.Warn => "SystemFillColorCautionBrush",
        StepState.Info => "AccentTextFillColorPrimaryBrush",
        _ => "TextFillColorTertiaryBrush",
    });

    public Style ActionStyle => Resource<Style>(_state == StepState.Todo ? "AccentButtonStyle" : "DefaultButtonStyle");

    private static T Resource<T>(string key) where T : class =>
        (T)Application.Current.Resources[key];

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
