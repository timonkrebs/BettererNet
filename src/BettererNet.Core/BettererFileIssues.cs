namespace BettererNet;

/// <summary>The set of issues a <see cref="BettererFileTest"/> reports, grouped by file.</summary>
public sealed class BettererFileIssues
{
    private readonly SortedDictionary<string, List<BettererFileIssue>> _files = new(StringComparer.Ordinal);

    /// <summary>
    /// The directory that the file paths are relative to, so that reporters find the files. It is not saved
    /// with the results, because it differs between machines.
    /// </summary>
    public string? BaseDirectory { get; init; }

    /// <summary>Issues keyed by file path (ordinal-sorted).</summary>
    public IReadOnlyDictionary<string, List<BettererFileIssue>> Files => _files;

    /// <summary>The total number of issues across all files.</summary>
    public int TotalCount => _files.Values.Sum(issues => issues.Count);

    /// <summary>
    /// Record an issue. An absolute path becomes relative to <see cref="BaseDirectory"/>, or to the current
    /// directory. The issue's hash is derived from its message, column, and length.
    /// </summary>
    public BettererFileIssues Add(string file, int line, int column, int length, string message)
    {
        var hash = BettererHash.Compute($"{message}|{column}|{length}");
        GetIssues(Portable(file)).Add(new BettererFileIssue
        {
            Line = line,
            Column = column,
            Length = length,
            Message = message,
            Hash = hash,
        });
        return this;
    }

    // The results file is shared between machines, and so are the paths in it.
    private string Portable(string file)
    {
        var root = BaseDirectory ?? Directory.GetCurrentDirectory();

        // A path that has only the root of the file system in common comes from another machine, such as a
        // container. The way there would differ between the machines that use the results, the path does not.
        return (Path.IsPathRooted(file) && FirstFolder(file) == FirstFolder(root) ? Path.GetRelativePath(root, file) : file).Replace('\\', '/');

        static string? FirstFolder(string path) => path.Split('/', '\\').ElementAtOrDefault(1)?.ToUpperInvariant();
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
    /// recognized by its message, so it may move to another line or column within its file. Of several
    /// equal issues, those on the closest lines are taken for the known ones.
    /// </summary>
    public static BettererFileIssuesDiff Diff(BettererFileIssues baseline, BettererFileIssues current)
    {
        var added = new List<BettererFileIssue>();
        var fixedIssues = new List<BettererFileIssue>();

        foreach (var file in baseline.Files.Keys.Union(current.Files.Keys, StringComparer.Ordinal))
        {
            var baselineIssues = baseline.Files.TryGetValue(file, out var b) ? b : [];
            var currentIssues = current.Files.TryGetValue(file, out var c) ? c : [];

            // Pair up exact matches (only the line differs) first, so that the issue left over as new is
            // the right one; then ignore the position altogether, which re-indenting code changes too.
            var (toCurrent, toBaseline) = BettererPairing.Pair(
                baselineIssues, currentIssues, issue => issue.Line, issue => issue.Hash, issue => issue.Message);
            added.AddRange(currentIssues.Where((_, i) => toBaseline[i] < 0));
            fixedIssues.AddRange(baselineIssues.Where((_, i) => toCurrent[i] < 0));
        }

        return new BettererFileIssuesDiff { New = added, Fixed = fixedIssues };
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
