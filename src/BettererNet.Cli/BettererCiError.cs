namespace BettererNet.Cli;

/// <summary>An error for the log of a CI system. The path, if there is one, starts at the root of the repository.</summary>
internal sealed record BettererCiError(string Title, string Message, string? SourcePath = null, int Line = 0, int Column = 0)
{
    private const string Tool = "Betterer";

    /// <summary>Why a run failed: an error for each new issue, and one for the test if the issues do not explain it.</summary>
    public static IEnumerable<BettererCiError> Of(BettererRunSummary run)
    {
        if (!run.IsFailure)
        {
            yield break;
        }

        var newIssues = BettererRunDiff.NewIssues(run);
        var reason = run switch
        {
            { Status: BettererRunStatus.Failed } => $"{run.Name} failed: {run.Error?.Message}",
            { Status: BettererRunStatus.Expired } => FormattableString.Invariant($"{run.Name} did not meet its goal by its deadline of {run.Deadline:yyyy-MM-dd}"),
            { IsOverBudget: true } => $"{run.Name} is over budget: {BettererCount.Of(run.Result)} exceeds the budget of {run.Budget}",
            _ => newIssues.Count == 0 ? $"{run.Name} got worse" : null,
        };

        if (reason is not null)
        {
            yield return new BettererCiError(Tool, reason);
        }

        foreach (var (file, issue) in newIssues)
        {
            yield return new BettererCiError($"{Tool} ({run.Name})", issue.Message, PathInRepository(file, run.BaseDirectory), issue.Line, issue.Column);
        }
    }

    /// <summary>The results file is out of date, which fails a CI run without any test being worse.</summary>
    public static IEnumerable<BettererCiError> Of(BettererSuiteSummary suite) =>
        suite.IsOutOfDate ? [new BettererCiError(Tool, $"{BettererOutOfDateMessage.Describe(suite)} {BettererOutOfDateMessage.Hint}")] : [];

    private static string PathInRepository(string file, string? baseDirectory)
    {
        // Paths of a test that does not say where they start are most likely relative to the current directory.
        var root = Path.GetFullPath(baseDirectory ?? string.Empty, Directory.GetCurrentDirectory());
        var repository = root;
        while (repository is not null && !Path.Exists(Path.Combine(repository, ".git")))
        {
            repository = Path.GetDirectoryName(repository);
        }

        var path = Path.GetFullPath(file, root);
        return repository is not null && File.Exists(path)
            ? Path.GetRelativePath(repository, path).Replace(Path.DirectorySeparatorChar, '/')
            : file;
    }
}
