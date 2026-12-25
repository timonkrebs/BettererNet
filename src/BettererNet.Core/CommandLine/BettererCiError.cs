namespace BettererNet;

/// <summary>An error for the log of a CI system. The path, if there is one, starts at the root of the repository.</summary>
internal sealed record BettererCiError(string Title, string Message, string? SourcePath = null, int Line = 0, int Column = 0)
{
    private const string Tool = "Betterer";

    /// <summary>Why a test failed: an error at the place of each new issue, and one for the test unless they say it all.</summary>
    public static IEnumerable<BettererCiError> Of(BettererRunSummary run, string baseDirectory)
    {
        if (!run.IsFailure)
        {
            yield break;
        }

        if (run is { IsOverBudget: true } or not { Status: BettererRunStatus.Worse, NewIssues.Count: > 0 })
        {
            yield return new BettererCiError(Tool, $"{run.Test.Name} {run.Reason}");
        }

        foreach (var issue in run.NewIssues)
        {
            var path = issue.File is null ? null : BettererRepositoryPath.Of(issue.File, baseDirectory);
            yield return new BettererCiError($"{Tool} ({run.Test.Name})", issue.Text, path, issue.Line, issue.Column);
        }
    }

    /// <summary>The results file is out of date, which fails the run although no test failed.</summary>
    public static IEnumerable<BettererCiError> Of(BettererSuiteSummary suite) =>
        suite.GetOutOfDateMessage() is { } message ? [new BettererCiError(Tool, message)] : [];
}
