namespace BettererNet;

/// <summary>The set of issues a <see cref="BettererFileTest"/> reports, grouped by file.</summary>
public sealed class BettererFileIssues
{
    private readonly SortedDictionary<string, List<BettererFileIssue>> _files = new(StringComparer.Ordinal);

    /// <summary>Issues keyed by file path (ordinal-sorted).</summary>
    public IReadOnlyDictionary<string, List<BettererFileIssue>> Files => _files;

    /// <summary>The total number of issues across all files.</summary>
    public int TotalCount => _files.Values.Sum(issues => issues.Count);

    /// <summary>Record an issue. The issue's hash is derived from its message, column, and length.</summary>
    public BettererFileIssues Add(string file, int line, int column, int length, string message)
    {
        var hash = BettererHash.Compute($"{message}|{column}|{length}");
        GetIssues(file).Add(new BettererFileIssue
        {
            Line = line,
            Column = column,
            Length = length,
            Message = message,
            Hash = hash,
        });
        return this;
    }

    internal void AddExisting(string file, BettererFileIssue issue) => GetIssues(file).Add(issue);

    private List<BettererFileIssue> GetIssues(string file)
    {
        if (!_files.TryGetValue(file, out var issues))
        {
            issues = new List<BettererFileIssue>();
            _files[file] = issues;
        }

        return issues;
    }

    /// <summary>
    /// Compare two results per file to report which issues are new and which were fixed. An issue is
    /// recognized by its message, so it may move to another line or column within its file.
    /// </summary>
    public static BettererFileIssuesDiff Diff(BettererFileIssues baseline, BettererFileIssues current)
    {
        var added = new List<BettererFileIssue>();
        var fixedIssues = new List<BettererFileIssue>();

        foreach (var file in baseline.Files.Keys.Union(current.Files.Keys, StringComparer.Ordinal))
        {
            var baselineIssues = baseline.Files.TryGetValue(file, out var b) ? (IReadOnlyList<BettererFileIssue>)b : [];
            var currentIssues = current.Files.TryGetValue(file, out var c) ? (IReadOnlyList<BettererFileIssue>)c : [];

            // Pair up exact matches (only the line differs) first, so that the issue left over as new is
            // the right one; then ignore the position altogether, which re-indenting code changes too.
            var unpairedCurrent = Unmatched(currentIssues, baselineIssues, issue => issue.Hash).ToList();
            var unpairedBaseline = Unmatched(baselineIssues, currentIssues, issue => issue.Hash).ToList();
            added.AddRange(Unmatched(unpairedCurrent, unpairedBaseline, issue => issue.Message));
            fixedIssues.AddRange(Unmatched(unpairedBaseline, unpairedCurrent, issue => issue.Message));
        }

        return new BettererFileIssuesDiff { New = added, Fixed = fixedIssues };
    }

    // Issues in `source` whose keys are not covered (as a multiset) by `other`.
    private static IEnumerable<BettererFileIssue> Unmatched(
        IReadOnlyList<BettererFileIssue> source,
        IReadOnlyList<BettererFileIssue> other,
        Func<BettererFileIssue, string> key)
    {
        var available = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var issue in other)
        {
            available[key(issue)] = available.GetValueOrDefault(key(issue)) + 1;
        }

        foreach (var issue in source)
        {
            if (available.TryGetValue(key(issue), out var count) && count > 0)
            {
                available[key(issue)] = count - 1;
            }
            else
            {
                yield return issue;
            }
        }
    }
}

/// <summary>The difference between two <see cref="BettererFileIssues"/> results.</summary>
public sealed class BettererFileIssuesDiff
{
    /// <summary>Issues in the current result that the baseline does not account for.</summary>
    public required IReadOnlyList<BettererFileIssue> New { get; init; }

    /// <summary>Issues in the baseline that the current result no longer contains.</summary>
    public required IReadOnlyList<BettererFileIssue> Fixed { get; init; }

    /// <summary>Whether both results contain the same issues.</summary>
    public bool IsUnchanged => New.Count == 0 && Fixed.Count == 0;
}
