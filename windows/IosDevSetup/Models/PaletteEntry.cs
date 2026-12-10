using Microsoft.UI.Xaml;

namespace IosDevSetup.Models;

/// <summary>One line of the command palette: a command, a recent project or a file.</summary>
public sealed class PaletteEntry
{
    public required string Title { get; init; }
    public string Detail { get; init; } = "";
    public string Shortcut { get; init; } = "";
    public string Glyph { get; init; } = "";
    /// <summary>"command", "project" or "file".</summary>
    public required string Kind { get; init; }
    /// <summary>Command id, project folder or file path.</summary>
    public required string Key { get; init; }
    public int Score { get; set; }

    public Visibility HasDetail => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasShortcut => Shortcut.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
}
