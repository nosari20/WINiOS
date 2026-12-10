namespace IosDevSetup.Services;

/// <summary>Where the editor page lives: a host name WebView2 serves from the extracted assets folder.</summary>
public static class EditorHost
{
    public const string Name = "editor.iosdevsetup.local";
    public const string Origin = "https://" + Name;
    public const string PageUrl = Origin + "/editor.html";

    /// <summary>
    /// How WebView2 starts for the editor:
    /// - Chromium asks the system resolver for the host even though WebView2 answers its requests from a folder,
    ///   and holds the page's files until the lookup ends: about 2 s for a ".local" name. Failing the lookup at
    ///   once keeps the first open fast; nothing for this host ever goes to the network.
    /// - No GPU process (about 68 MB): the editor is text in the page, minimap off, and draws fine in software.
    /// </summary>
    public const string BrowserArguments = "--host-resolver-rules=\"MAP " + Name + " ~NOTFOUND\" --disable-gpu";
}
