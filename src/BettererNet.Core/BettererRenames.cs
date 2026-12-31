namespace BettererNet;

/// <summary>Finds files that were moved or renamed, because their issues would pass for new ones otherwise.</summary>
internal static class BettererRenames
{
    // More of them at once take long, and gigabytes of memory. Git compares at most 1000 files with 1000 others, too.
    private const int MaxPairs = 1_000_000;

    /// <summary>
    /// Find the files that have another name now. The old file is gone, and at least half of the issues are the same in a new
    /// one, or any if only the folder is another one.
    /// </summary>
    /// <param name="before">The issues with the old names.</param>
    /// <param name="now">The issues with the new names.</param>
    /// <param name="exists">Whether there is such a file now. By default, a file without issues is gone.</param>
    /// <returns>The new names by the old ones.</returns>
    public static IReadOnlyDictionary<string, string> Find(BettererIssues before, BettererIssues now, Func<string, bool>? exists = null)
    {
        var (old, current) = (ByName(before), ByName(now));
        var gone = old.Where(file => !current.Contains(file.Key) && exists?.Invoke(file.Key) != true).Select(file => new IssuesOfFile(file)).ToHashSet();
        var added = current.Where(file => !old.Contains(file.Key) && exists?.Invoke(file.Key) != false).Select(file => new IssuesOfFile(file)).ToHashSet();
        var renames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        MatchPaths(minSimilarity: 1);
        Match(gone.SelectMany(_ => added, (from, to) => (from, to)), minSimilarity: 0.5);
        MatchPaths(minSimilarity: 0);
        return renames;

        // A big folder that was moved can have too many files to compare each with every other one, but their paths still end
        // the same. The longest ends come first, because there can be an Index.cshtml in every folder.
        void MatchPaths(double minSimilarity)
        {
            for (var length = 10; length > 0; length--)
            {
                var pairs = gone.Join(added, file => file.EndOfPath(length), file => file.EndOfPath(length), (from, to) => (from, to), StringComparer.OrdinalIgnoreCase);
                Match(pairs, minSimilarity);
            }
        }

        // The most similar files first. Of those, the ones whose paths end the same, and then the ones with the most issues at
        // the same place.
        void Match(IEnumerable<(IssuesOfFile From, IssuesOfFile To)> pairs, double minSimilarity)
        {
            var candidates = pairs.Take(MaxPairs)
                .Select(pair => (pair.From, pair.To, Similarity: (double)CountCommon(pair.From.Texts, pair.To.Texts) / Math.Max(pair.From.Count, pair.To.Count)))
                .Where(pair => pair.Similarity > 0 && pair.Similarity >= minSimilarity)
                .OrderByDescending(pair => pair.Similarity)
                .ThenByDescending(pair => pair.From.Path.Zip(pair.To.Path).TakeWhile(part => part.First.Equals(part.Second, StringComparison.OrdinalIgnoreCase)).Count())
                .ThenByDescending(pair => CountCommon(pair.From.Places, pair.To.Places));
            foreach (var (from, to, _) in candidates)
            {
                if (gone.Contains(from) && added.Remove(to))
                {
                    gone.Remove(from);
                    renames.Add(from.Name, to.Name);
                }
            }
        }
    }

    private static ILookup<string, BettererIssue> ByName(BettererIssues issues) =>
        issues.All.Where(issue => issue.File is not null).ToLookup(issue => issue.File!, StringComparer.OrdinalIgnoreCase);

    private static int CountCommon<T>(Dictionary<T, int> left, Dictionary<T, int> right) where T : notnull =>
        left.Sum(item => Math.Min(item.Value, right.GetValueOrDefault(item.Key)));

    private sealed class IssuesOfFile(IGrouping<string, BettererIssue> issues)
    {
        public string Name { get; } = issues.Key;

        /// <summary>The name of the file, that of its folder, that of the folder around it and so on.</summary>
        public string[] Path { get; } = [.. issues.Key.Split('/').Reverse()];

        public int Count { get; } = issues.Count();

        public Dictionary<string, int> Texts { get; } = issues.CountBy(BettererMessageNumbers.Hide).ToDictionary();

        public Dictionary<(int, int, string), int> Places { get; } = issues.CountBy(issue => (issue.Line, issue.Column, issue.Text)).ToDictionary();

        public string EndOfPath(int length) => string.Join('/', Path.Take(length));
    }
}
