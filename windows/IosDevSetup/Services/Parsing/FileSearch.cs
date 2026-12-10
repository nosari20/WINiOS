namespace IosDevSetup.Services;

/// <summary>
/// Go to file (Ctrl+P): the project's files for a query. Nothing typed lists them by their path in the
/// project; otherwise the file name is matched like the command palette (<see cref="FuzzyMatch"/>), and a
/// query with a / or \ is matched against the path too ("core/count" for Sources/Core/Counter.swift).
/// </summary>
public static class FileSearch
{
    public static IReadOnlyList<string> Rank(string query, IReadOnlyList<string> files, string root, int max = 80)
    {
        query = query.Trim().Replace('\\', '/');
        string Relative(string file) => Path.GetRelativePath(root, file).Replace('\\', '/');
        if (query.Length == 0)
            return files.OrderBy(Relative, StringComparer.OrdinalIgnoreCase).Take(max).ToList();

        var withFolder = query.Contains('/');
        return files
            .Select(file =>
            {
                var relative = Relative(file);
                var name = Path.GetFileName(file);
                var score = Math.Max(FuzzyMatch.Score(query, name), FuzzyMatch.Score(query, Humps(name)));
                if (withFolder) score = Math.Max(score, FuzzyMatch.Score(query, relative));
                return (file, relative, score);
            })
            .Where(m => m.score > 0)
            .OrderByDescending(m => m.score)
            .ThenBy(m => m.relative, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(m => m.file)
            .ToList();
    }

    // "ContentView.swift" -> "Content View.swift", so "cv" matches at word starts as Swift names are written.
    private static string Humps(string name)
    {
        var text = new System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]))) text.Append(' ');
            text.Append(name[i]);
        }
        return text.ToString();
    }
}
