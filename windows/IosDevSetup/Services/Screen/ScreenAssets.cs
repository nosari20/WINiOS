namespace IosDevSetup.Services.Screen;

/// <summary>
/// The screen page's files, served from the app's embedded resources at <c>http://127.0.0.1:&lt;port&gt;/app/&lt;file&gt;</c>
/// (so the page has the same origin as the screen server). Only the four page files, nothing else.
/// </summary>
public static class ScreenAssets
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["screen.html"] = "text/html; charset=utf-8",
        ["screen.js"] = "text/javascript; charset=utf-8",
        ["screen-core.js"] = "text/javascript; charset=utf-8",
        ["screen.css"] = "text/css; charset=utf-8",
    };

    /// <summary>The embedded resource name and content type for a request, or null when it isn't a page file.</summary>
    public static (string Resource, string ContentType)? Resolve(Uri uri, int port)
    {
        if (uri.Scheme != Uri.UriSchemeHttp || uri.Host != "127.0.0.1" || uri.Port != port) return null;
        const string prefix = "/app/";
        var path = uri.AbsolutePath;
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var file = path[prefix.Length..];
        return Files.TryGetValue(file, out var type) ? ("screen/" + file, type) : null;
    }

    public static Stream? Open(string resource) => typeof(ScreenAssets).Assembly.GetManifestResourceStream(resource);
}
