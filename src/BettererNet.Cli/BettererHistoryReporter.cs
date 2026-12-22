namespace BettererNet.Cli;

/// <summary>
/// Appends a per-test count snapshot to a history file each run and renders a markdown burn-down
/// alongside it (at the same path with a <c>.md</c> extension). Wired via <c>--history</c>.
/// </summary>
public sealed class BettererHistoryReporter : IBettererReporter
{
    private readonly string _historyPath;

    /// <summary>Create a reporter that records to the history file at <paramref name="historyPath"/>.</summary>
    public BettererHistoryReporter(string historyPath) => _historyPath = historyPath;

    /// <inheritdoc />
    public void ReportRun(BettererRunSummary run)
    {
    }

    /// <inheritdoc />
    public void ReportSuite(BettererSuiteSummary suite)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var run in suite.Runs.Where(run => run.Status is not (BettererRunStatus.Failed or BettererRunStatus.Skipped)))
        {
            // The others have no result. Leaving them out shows up as a gap, not as zero issues.
            counts[run.Name] = BettererCount.Of(run.Result);
        }

        // IBettererReporter is synchronous, so use the history's synchronous I/O rather than
        // blocking on its async counterparts.
        var history = BettererHistory.Load(_historyPath);
        history.Append(new BettererHistorySnapshot { Timestamp = DateTimeOffset.UtcNow, Counts = counts });
        history.Save();

        File.WriteAllText(Path.ChangeExtension(_historyPath, ".md"), history.RenderMarkdown());
    }
}
