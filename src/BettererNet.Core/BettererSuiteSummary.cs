namespace BettererNet;

/// <summary>The aggregated result of running a suite of Betterer tests.</summary>
public sealed class BettererSuiteSummary
{
    /// <summary>The result of each test, in the order the tests were supplied.</summary>
    public required IReadOnlyList<BettererRunSummary> Runs { get; init; }

    /// <summary>
    /// The names of the tests whose recorded result is out of date: the run produced a result that
    /// belongs in the results file, but the run was read-only (as in <c>betterernet ci</c>), so it was
    /// not recorded. Always empty for a run that writes its results.
    /// </summary>
    public IReadOnlyList<string> OutOfDateTests { get; init; } = [];

    /// <summary>Whether any test in the suite failed (worse, failed, or expired).</summary>
    public bool IsFailure => Runs.Any(run => run.IsFailure);

    /// <summary>
    /// Whether the results file is out of date, i.e. a run that writes would change it
    /// (see <see cref="OutOfDateTests"/>). This is not a test failure, but it fails a CI run.
    /// </summary>
    public bool IsOutOfDate => OutOfDateTests.Count > 0;

    /// <summary>The number of runs that ended in the given status.</summary>
    public int CountOf(BettererRunStatus status) => Runs.Count(run => run.Status == status);
}
