namespace BettererNet;

/// <summary>Writes a line for each test, the reason if it fails, and a summary.</summary>
internal sealed class BettererConsoleReporter(TextWriter output) : IBettererReporter
{
    public void ReportRun(BettererRunSummary run)
    {
        output.WriteLine(Describe(run));

        // Where the function of a script failed. The errors of BettererNet itself say enough.
        var places = run.Error?.StackTrace?.Split(Environment.NewLine).Where(frame => frame.Contains(":line ") && !frame.Contains(" at BettererNet.")) ?? [];
        foreach (var line in run.IsFailure ? run.ListNewIssues().Prepend(run.Reason).Concat(places) : [])
        {
            output.WriteLine($"      {line}");
        }
    }

    public void ReportSuite(BettererSuiteSummary suite)
    {
        output.WriteLine(Describe(suite));
        if ((suite.GetOutOfDateMessage() ?? suite.GetOrphansMessage()) is { } message)
        {
            output.WriteLine(message);
        }
    }

    /// <summary>The line for a test, which the reporters for CI systems write too.</summary>
    internal static string Describe(BettererRunSummary run)
    {
        var change = run.Result is null ? string.Empty : $": {DescribeChange(run)}";
        var owner = run.Test.Owner is null ? string.Empty : $" (owner: {run.Test.Owner})";
        return $"  [{NameOf(run.Status)}] {run.Test.Name}{change}{owner}".ReplaceLineEndings(" ");
    }

    /// <summary>The summary, which the reporters for CI systems write too.</summary>
    internal static string Describe(BettererSuiteSummary suite)
    {
        var counts = suite.Runs.CountBy(run => run.Status).OrderBy(count => count.Key).Select(count => $"{count.Value} {NameOf(count.Key)}");
        return $"{(suite.IsFailure ? "FAILED" : "OK")}: {suite.Runs.Count} test(s), {string.Join(", ", counts)}.";
    }

    internal static string NameOf(BettererRunStatus status) => status.ToString().ToLowerInvariant();

    /// <summary>The current number, or the current number of issues, and the recorded one if it is another.</summary>
    internal static string DescribeChange(BettererRunSummary run)
    {
        var (before, now) = (run.Baseline?.Size, run.Result?.Size);
        return before is not null && before != now ? FormattableString.Invariant($"{before} -> {now}")
            : run.Status == BettererRunStatus.Better ? $"{now}, with better numbers in the messages"
            : FormattableString.Invariant($"{now}");
    }
}
