namespace BettererNet;

/// <summary>Sums up what is recorded for a test: which issues are the most frequent, and where most of them are.</summary>
internal static class BettererResultsOverview
{
    private const int MaxLines = 10;
    private const int MaxTextLength = 100;

    /// <param name="output">Where to write.</param>
    /// <param name="name">The name of the test.</param>
    /// <param name="result">What is recorded for it.</param>
    /// <param name="test">The test itself, if it is known.</param>
    /// <param name="isOrphan">Whether there is no such test any more.</param>
    public static void Write(TextWriter output, string name, BettererResult result, BettererTest? test, bool isOrphan = false)
    {
        // Only the first line of a message says what it is about. The others are details, such as a stack trace.
        var issues = ((result as BettererIssues)?.All ?? []).Select(issue => issue with { Message = issue.Message.Split('\n')[0].TrimEnd() }).ToList();
        var files = issues.Select(issue => issue.File).OfType<string>().ToList();
        var note = isOrphan ? " (no test)" : test?.Owner is null ? string.Empty : $" (owner: {test.Owner})";
        var spread = files.Count == 0 ? string.Empty : $" across {files.Distinct().Count()} file(s)";
        var budget = test?.Budget is null ? string.Empty : FormattableString.Invariant($", budget: {test.Budget}");
        output.WriteLine($"  - {name}{note}: {result}{spread}{budget}");

        if (files.Count > 0 || issues.Exists(issue => issue.Rule is not null || issue.Message.ContainsAny(' ', '/')))
        {
            WriteRules(output, issues);
            WritePlaces(output, files, '/');
        }
        else
        {
            // Names of types that break a rule of the architecture. Their folders are the namespaces.
            WritePlaces(output, issues.Select(issue => issue.Message), '.');
        }
    }

    // An issue without a rule, such as what a pattern matched, stands for itself. A rule is listed with its message if that
    // is always the same.
    private static void WriteRules(TextWriter output, IEnumerable<BettererIssue> issues)
    {
        var rules = issues
            .GroupBy(issue => issue.Rule ?? issue.Message)
            .Select(rule => (Count: rule.Count(), Text: Shorten(rule.DistinctBy(issue => issue.Text).Count() == 1 ? rule.First().Text : rule.Key)))
            .OrderByDescending(rule => rule.Count).ThenBy(rule => rule.Text, StringComparer.Ordinal)
            .ToList();

        WriteLines(output, "Most frequent", [.. rules.Take(MaxLines)], omitted: rules.Count - MaxLines);

        static string Shorten(string text) => text.Length <= MaxTextLength ? text : $"{text[..MaxTextLength]}...";
    }

    // A tree of the places with the most issues, in which a folder counts everything below it.
    private static void WritePlaces(TextWriter output, IEnumerable<string> files, char separator)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            for (var place = file; place.Length > 0; place = ParentOf(place))
            {
                counts[place] = counts.GetValueOrDefault(place) + 1;
            }
        }

        // Leave out a folder if all of its issues are in a single subfolder or file.
        foreach (var (place, count) in counts.ToList())
        {
            if (counts.GetValueOrDefault(ParentOf(place)) == count)
            {
                counts.Remove(ParentOf(place));
            }
        }

        // The other folders have more issues than anything in them, so no place is listed without its folder.
        var top = counts
            .OrderByDescending(place => place.Value).ThenBy(place => place.Key, StringComparer.Ordinal)
            .Take(MaxLines)
            .ToList();

        var lines = new List<(int Count, string Text)>();
        AddContentsOf(folder: string.Empty, indent: string.Empty);
        WriteLines(output, "Most affected", lines, omitted: counts.Count - MaxLines);

        void AddContentsOf(string folder, string indent)
        {
            foreach (var (place, count) in top.Where(place => ListedParentOf(place.Key) == folder))
            {
                lines.Add((count, indent + (folder.Length == 0 ? place : place[(folder.Length + 1)..])));
                AddContentsOf(place, indent + "  ");
            }
        }

        string ListedParentOf(string place)
        {
            var parent = ParentOf(place);
            return parent.Length == 0 || counts.ContainsKey(parent) ? parent : ListedParentOf(parent);
        }

        string ParentOf(string place) => place.LastIndexOf(separator) is > 0 and var end ? place[..end] : string.Empty;
    }

    private static void WriteLines(TextWriter output, string title, List<(int Count, string Text)> lines, int omitted)
    {
        if (lines.Count == 0)
        {
            return;
        }

        output.WriteLine($"      {title}:");
        var width = lines.Max(line => line.Count).ToString().Length;
        foreach (var (count, text) in lines)
        {
            output.WriteLine($"        {count.ToString().PadLeft(width)}  {text}");
        }

        if (omitted > 0)
        {
            output.WriteLine($"        ... and {omitted} more");
        }
    }
}
