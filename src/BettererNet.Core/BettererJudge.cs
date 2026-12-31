namespace BettererNet;

/// <summary>The rules that decide whether a result passes, and whether it is recorded.</summary>
internal static class BettererJudge
{
    /// <summary>Compare the result of a test with what is recorded.</summary>
    /// <param name="test">The test.</param>
    /// <param name="result">What it measured.</param>
    /// <param name="baseline">What is recorded, or <c>null</c> in the first run.</param>
    /// <param name="options">What the run accepts.</param>
    public static BettererRunSummary Judge(BettererTest test, BettererResult result, BettererResult? baseline, BettererRunOptions options)
    {
        if (result is BettererIssues && (test.BiggerIsBetter || test.Tolerance != 0))
        {
            return Fail($"finds issues, but {nameof(test.BiggerIsBetter)} and {nameof(test.Tolerance)} are for numbers");
        }

        if (baseline is not null && baseline.GetType() != result.GetType())
        {
            if (!options.Update)
            {
                return Fail(
                    "does not fit its recorded result. If the test changed on purpose, replace the result with --update " +
                    "(BETTERER_UPDATE=1 in a test framework)");
            }

            baseline = null;
        }

        // The difference between two decimal fractions is rarely exact: 80.2 - 80.1 is a bit more than 0.1.
        var tolerance = test.Tolerance * (1 + 1e-6);

        var (newIssues, hasBetterNumbers) = result is BettererIssues issues ? issues.ChangesSince(baseline as BettererIssues) : ([], false);
        var isWorse = baseline is not null && (newIssues.Count > 0 || DistanceTo(baseline.Size) > tolerance);
        var isProgress = baseline is null || (!isWorse && (hasBetterNumbers || DistanceTo(baseline.Size) < -tolerance));

        var isOverBudget = test.Budget is { } budget && DistanceTo(budget) > 0;
        var meetsGoal = test.Goal is { } goal && DistanceTo(goal) <= 0;
        var isExpired = !meetsGoal && test.Deadline < DateOnly.FromDateTime(DateTime.UtcNow);

        // Somebody has to agree to the first issues, but not to a first result without any.
        var isClean = result.Size == 0 && !test.BiggerIsBetter;
        var isAccepted = baseline is not null || meetsGoal || isClean || options.AcceptsNew || options.Update;

        var status =
            isOverBudget ? BettererRunStatus.Worse
            : isExpired ? BettererRunStatus.Expired
            : isWorse ? (options.Update ? BettererRunStatus.Updated : BettererRunStatus.Worse)
            : meetsGoal ? BettererRunStatus.Complete
            : baseline is null ? BettererRunStatus.New
            : isProgress ? BettererRunStatus.Better
            : BettererRunStatus.Same;

        // An update records everything as it is now, also where the known issues are. But no run records more than the budget.
        var shouldRecord = !isOverBudget && (options.Update || (isAccepted && isProgress));

        return new BettererRunSummary(test, status)
        {
            Result = result,
            Baseline = baseline,
            NewIssues = newIssues,
            IsOverBudget = isOverBudget,
            ShouldRecord = shouldRecord,
            IsOutOfDate = shouldRecord && options.IsReadOnly,
            Reason = status switch
            {
                BettererRunStatus.Worse when isOverBudget =>
                    FormattableString.Invariant($"is over budget: {result} instead of at {(test.BiggerIsBetter ? "least" : "most")} {test.Budget}"),
                BettererRunStatus.Worse when newIssues.Count > 0 => $"got worse: {newIssues.Count} new issue(s)",
                BettererRunStatus.Worse => $"got worse: {result} instead of {baseline}",
                BettererRunStatus.Expired => FormattableString.Invariant($"did not meet its goal of {test.Goal} by {test.Deadline:yyyy-MM-dd}: {result}"),
                BettererRunStatus.New when !isAccepted => $"has no recorded result yet, and its first one is {result}",
                _ => null,
            },
        };

        BettererRunSummary Fail(string reason) => new(test, BettererRunStatus.Failed) { Reason = reason };

        // How much worse the result is than a number. Fewer issues are better. For numbers, the test decides.
        double DistanceTo(double number) => test.BiggerIsBetter ? number - result.Size : result.Size - number;
    }
}
