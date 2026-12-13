namespace BettererNet;

/// <summary>
/// Factory for file tests: tests that report a set of issues per file. The result gets better as
/// the total issue count shrinks and worse as it grows (issues may be swapped freely at the same
/// count). This is the shape the regex, coverage, SARIF, dotnet-format, and Roslyn integrations build on.
/// </summary>
public static class BettererFileTest
{
    private static readonly BettererConstraint<BettererFileIssues> CountConstraint =
        (current, baseline) => BettererConstraints.Smaller(current.TotalCount, baseline.TotalCount);

    /// <summary>A goal of zero issues — the test completes once the file(s) are clean.</summary>
    public static Func<BettererFileIssues, bool> NoIssues => issues => issues.TotalCount == 0;

    /// <summary>Create a file test from an asynchronous function that reports the current issues.</summary>
    /// <param name="name">The key the result is stored under in the results file.</param>
    /// <param name="test">Produces the current set of issues.</param>
    /// <param name="goal">Optional predicate that marks the test complete once it holds (e.g. <see cref="NoIssues"/>).</param>
    /// <param name="deadline">Optional date after which the test fails until the goal is met.</param>
    /// <param name="fingerprint">Optional fingerprint of the test's inputs; lets the run cache skip the test while they are unchanged.</param>
    public static BettererTest<BettererFileIssues> Create(
        string name,
        Func<CancellationToken, Task<BettererFileIssues>> test,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        Func<string?>? fingerprint = null) =>
        new(name, test, CountConstraint, BettererFileIssuesSerializer.Instance, goal, deadline, fingerprint: fingerprint);

    /// <summary>Create a file test from a synchronous function that reports the current issues.</summary>
    /// <param name="name">The key the result is stored under in the results file.</param>
    /// <param name="test">Produces the current set of issues.</param>
    /// <param name="goal">Optional predicate that marks the test complete once it holds (e.g. <see cref="NoIssues"/>).</param>
    /// <param name="deadline">Optional date after which the test fails until the goal is met.</param>
    /// <param name="fingerprint">Optional fingerprint of the test's inputs; lets the run cache skip the test while they are unchanged.</param>
    public static BettererTest<BettererFileIssues> Create(
        string name,
        Func<BettererFileIssues> test,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        Func<string?>? fingerprint = null) =>
        Create(name, _ => Task.FromResult(test()), goal, deadline, fingerprint);
}
