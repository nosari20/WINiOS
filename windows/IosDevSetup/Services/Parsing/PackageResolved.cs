using System.Text.Json;

namespace IosDevSetup.Services;

/// <summary>
/// A package version SwiftPM resolved. Kind is "remoteSourceControl", "localSourceControl" or
/// "registry" (null in version 1 files). Registry pins have no revision; branch pins have no version.
/// </summary>
public sealed record ResolvedPin(string Identity, string Location, string? Kind, string? Version, string? Branch, string? Revision);

/// <summary>Package.resolved (format versions 1, 2 and 3), read with <see cref="JsonDocument"/>.</summary>
public sealed class PackageResolved
{
    private PackageResolved(int version, string? originHash, IReadOnlyList<ResolvedPin> pins)
    {
        Version = version;
        OriginHash = originHash;
        Pins = pins;
    }

    /// <summary>The file format version (1, 2 or 3).</summary>
    public int Version { get; }

    /// <summary>Hash of the manifests the pins were resolved from (version 3).</summary>
    public string? OriginHash { get; }

    public IReadOnlyList<ResolvedPin> Pins { get; }

    /// <summary>The pin with this identity (case-insensitive), or null.</summary>
    public ResolvedPin? Find(string identity) =>
        Pins.FirstOrDefault(p => string.Equals(p.Identity, identity, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads Package.resolved. Throws <see cref="FormatException"/> when it isn't one.</summary>
    public static PackageResolved Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("Package.resolved isn't a JSON object.");
            var version = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

            // Version 1: { "object": { "pins": [ { "package", "repositoryURL", "state" } ] } }
            if (root.TryGetProperty("object", out var obj) && obj.ValueKind == JsonValueKind.Object
                && obj.TryGetProperty("pins", out var v1Pins) && v1Pins.ValueKind == JsonValueKind.Array)
                return new PackageResolved(version == 0 ? 1 : version, null, ReadPins(v1Pins, v1: true));

            // Versions 2 and 3: { "pins": [ { "identity", "kind", "location", "state" } ] }
            if (root.TryGetProperty("pins", out var pins) && pins.ValueKind == JsonValueKind.Array)
                return new PackageResolved(version, StringProperty(root, "originHash"), ReadPins(pins, v1: false));

            throw new FormatException("Package.resolved has no pins.");
        }
        catch (JsonException ex)
        {
            throw new FormatException("Package.resolved isn't valid JSON: " + ex.Message, ex);
        }
    }

    public static bool TryParse(string json, out PackageResolved? resolved)
    {
        try
        {
            resolved = Parse(json);
            return true;
        }
        catch (FormatException)
        {
            resolved = null;
            return false;
        }
    }

    private static List<ResolvedPin> ReadPins(JsonElement pins, bool v1)
    {
        var list = new List<ResolvedPin>();
        foreach (var pin in pins.EnumerateArray())
        {
            if (pin.ValueKind != JsonValueKind.Object) continue;
            var location = StringProperty(pin, v1 ? "repositoryURL" : "location");
            if (string.IsNullOrEmpty(location)) continue;
            var identity = v1 ? null : StringProperty(pin, "identity");
            var state = pin.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.Object ? s : default;
            list.Add(new ResolvedPin(
                string.IsNullOrEmpty(identity) ? PackageManifest.IdentityFor(location) : identity,
                location,
                v1 ? null : StringProperty(pin, "kind"),
                StringProperty(state, "version"),
                StringProperty(state, "branch"),
                StringProperty(state, "revision")));
        }
        return list;
    }

    private static string? StringProperty(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() : null;
}
