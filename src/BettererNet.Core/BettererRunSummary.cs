namespace BettererNet;

/// <summary>How a test ended.</summary>
internal enum BettererRunStatus
{
    /// <summary>There was no recorded result yet.</summary>
    New,

    /// <summary>The result is better than the recorded one.</summary>
    Better,

    /// <summary>Nothing changed, except for the position of issues.</summary>
    Same,

    /// <summary>The result is worse than the recorded one, or over budget.</summary>
    Worse,

    /// <summary>The result is worse, but the run accepts that.</summary>
    Updated,

    /// <summary>The goal is met.</summary>
    Complete,

    /// <summary>The goal is not met, but the deadline is over.</summary>
    Expired,

    /// <summary>The test was left out.</summary>
    Skipped,

    /// <summary>The test could not be run, or its result not be compared.</summary>
    Failed,
}

/// <summary>How a test ended, and why.</summary>
internal sealed record BettererRunSummary(BettererTest Test, BettererRunStatus Status)
{
    private const int MaxIssuesShown = 10;

    /// <summary>What the test measured, unless it was skipped or failed.</summary>
    public BettererResult? Result { get; init; }

    /// <summary>What was recorded before, if anything.</summary>
    public BettererResult? Baseline { get; init; }

    /// <summary>The issues that were not recorded before.</summary>
    public IReadOnlyList<BettererIssue> NewIssues { get; init; } = [];

    /// <summary>Why this fails the run, or <c>null</c> if it does not. It continues a sentence that starts with the name of the test.</summary>
    public string? Reason { get; init; }

    /// <summary>Whether the result breaks the budget of the test.</summary>
    public bool IsOverBudget { get; init; }

    /// <summary>The exception that the test threw, if it did.</summary>
    public Exception? Error { get; init; }

    /// <summary>Whether the result belongs in the results file.</summary>
    public bool ShouldRecord { get; init; }

    /// <summary>Whether the result should be in the results file, but the run is not allowed to write it.</summary>
    public bool IsOutOfDate { get; init; }

    public bool IsFailure => Reason is not null;

    /// <summary>The first new issues, a line each.</summary>
    public IEnumerable<string> ListNewIssues() => NewIssues.Take(MaxIssuesShown).Select(issue => $"+ {issue}")
        .Concat(NewIssues.Count > MaxIssuesShown ? [$"... and {NewIssues.Count - MaxIssuesShown} more"] : []);

    public static BettererRunSummary Failed(BettererTest test, Exception error) =>
        new(test, BettererRunStatus.Failed) { Error = error, Reason = $"failed: {error.Message}" };
}
