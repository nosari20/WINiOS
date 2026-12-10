using System.Collections.ObjectModel;
using System.ComponentModel;

namespace IosDevSetup.Models;

/// <summary>A file or folder in the project tree. Folders load their children when first expanded.</summary>
public sealed partial class FileNode : INotifyPropertyChanged
{
    private bool _isExpanded;
    private bool _hasUnrealizedChildren;

    public FileNode(string path, bool isFolder)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        IsFolder = isFolder;
        _hasUnrealizedChildren = isFolder;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; }
    public string Name { get; }
    public bool IsFolder { get; }
    public ObservableCollection<FileNode> Children { get; } = [];

    /// <summary>Children have been read from disk.</summary>
    public bool IsLoaded { get; set; }

    public bool HasUnrealizedChildren
    {
        get => _hasUnrealizedChildren;
        set { if (_hasUnrealizedChildren != value) { _hasUnrealizedChildren = value; Notify(nameof(HasUnrealizedChildren)); } }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded != value) { _isExpanded = value; Notify(nameof(IsExpanded)); } }
    }

    /// <summary>Segoe Fluent Icons glyph for the item.</summary>
    public string Glyph => IsFolder ? "" : System.IO.Path.GetExtension(Name).ToLowerInvariant() switch
    {
        _ when Name == "Package.swift" => "",
        ".swift" or ".m" or ".h" or ".c" or ".cpp" or ".mm" or ".metal" => "",
        ".yml" or ".yaml" or ".json" or ".plist" or ".entitlements" or ".xcconfig" => "",
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".svg" or ".heic" or ".pdf" => "",
        ".md" or ".txt" => "",
        _ => "",
    };

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
