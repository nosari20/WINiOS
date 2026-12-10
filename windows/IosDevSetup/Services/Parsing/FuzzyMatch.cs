namespace IosDevSetup.Services;

/// <summary>Scores how well a typed query matches a label, like a command palette: every word of the
/// query must match, at a word start (best), anywhere, or as letters in order ("bdr" → "Build and run").</summary>
public static class FuzzyMatch
{
    /// <summary>0 when it doesn't match; higher is better.</summary>
    public static int Score(string query, string label)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return 1;
        var total = 0;
        foreach (var word in words)
        {
            var score = WordScore(word, label);
            if (score == 0) return 0;
            total += score;
        }
        // Shorter labels win ties: "Build" before "Build and run" for "build".
        return total * 100 - Math.Min(label.Length, 99);
    }

    private static int WordScore(string word, string label)
    {
        var index = label.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        if (index == 0) return 40;
        if (index > 0)
        {
            var before = label[index - 1];
            return char.IsLetterOrDigit(before) ? 15 : 30;
        }
        // Letters in order, at least two of them at word starts: "bdr" → "BuilD and Run".
        var at = 0;
        var starts = 0;
        foreach (var c in word)
        {
            var found = -1;
            for (var i = at; i < label.Length; i++)
            {
                if (char.ToLowerInvariant(label[i]) != char.ToLowerInvariant(c)) continue;
                found = i;
                break;
            }
            if (found < 0) return 0;
            if (found == 0 || !char.IsLetterOrDigit(label[found - 1])) starts++;
            at = found + 1;
        }
        return word.Length >= 2 && starts >= Math.Min(2, word.Length) ? 8 : word.Length >= 3 ? 3 : 0;
    }
}
