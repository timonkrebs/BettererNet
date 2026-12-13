using System.Text;

namespace BettererNet.Cli;

/// <summary>
/// Reporter for GitHub Actions: emits <c>::error::</c> workflow annotations for failing tests and for
/// an out-of-date results file, and appends a markdown summary table to the job's step summary
/// (<c>$GITHUB_STEP_SUMMARY</c>).
/// </summary>
public sealed class BettererGitHubActionsReporter : IBettererReporter
{
    private readonly TextWriter _output;
    private readonly string? _stepSummaryPath;

    /// <summary>Create the reporter.</summary>
    /// <param name="output">Where the annotations are written. Defaults to standard output.</param>
    /// <param name="stepSummaryPath">The step-summary file to append to. Defaults to <c>$GITHUB_STEP_SUMMARY</c>.</param>
    public BettererGitHubActionsReporter(TextWriter? output = null, string? stepSummaryPath = null)
    {
        _output = output ?? Console.Out;
        _stepSummaryPath = stepSummaryPath ?? Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
    }

    /// <inheritdoc />
    public void ReportRun(BettererRunSummary run)
    {
        if (run.Status == BettererRunStatus.Failed)
        {
            _output.WriteLine($"::error title=Betterer::{Escape($"{run.Name} failed: {run.Error?.Message}")}");
            return;
        }

        if (run.Status is not (BettererRunStatus.Worse or BettererRunStatus.Expired))
        {
            return;
        }

        var newIssues = BettererRunDiff.NewIssues(run);
        if (newIssues.Count == 0)
        {
            // No per-issue detail (e.g. a counting test): a single test-level annotation.
            _output.WriteLine($"::error title=Betterer::{Escape($"{run.Name} got {Describe(run.Status)}")}");
            return;
        }

        // One annotation per new issue so each lands on the right line in the PR diff.
        foreach (var (file, issue) in newIssues)
        {
            _output.WriteLine(
                $"::error title=Betterer ({Escape(run.Name)}),file={EscapeProperty(file)},line={issue.Line},col={issue.Column}::{Escape(issue.Message)}");
        }
    }

    /// <inheritdoc />
    public void ReportSuite(BettererSuiteSummary suite)
    {
        // An out-of-date results file fails a CI run without any test being worse, so no per-test
        // annotation explains the red job. Say it here.
        var outOfDate = suite.IsOutOfDate
            ? $"{BettererOutOfDateMessage.Describe(suite)} {BettererOutOfDateMessage.Hint}"
            : null;

        if (outOfDate is not null)
        {
            _output.WriteLine($"::error title=Betterer::{Escape(outOfDate)}");
        }

        if (string.IsNullOrEmpty(_stepSummaryPath))
        {
            return;
        }

        var summary = new StringBuilder();
        summary.AppendLine("## Betterer");
        summary.AppendLine();
        summary.AppendLine(suite.IsFailure || suite.IsOutOfDate ? "**Result: FAILED**" : "**Result: OK**");
        summary.AppendLine();
        if (outOfDate is not null)
        {
            summary.AppendLine(outOfDate);
            summary.AppendLine();
        }

        summary.AppendLine("| Test | Status |");
        summary.AppendLine("| --- | --- |");
        foreach (var run in suite.Runs)
        {
            summary.AppendLine($"| {run.Name} | {Describe(run.Status)} |");
        }

        summary.AppendLine();

        try
        {
            File.AppendAllText(_stepSummaryPath, summary.ToString());
        }
        catch
        {
            // Best effort: a missing/unwritable step-summary file shouldn't fail the run.
        }
    }

    private static string Describe(BettererRunStatus status) => status.ToString().ToLowerInvariant();

    // Escape per the GitHub Actions workflow-command spec.
    private static string Escape(string value) =>
        value.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");

    private static string EscapeProperty(string value) =>
        Escape(value).Replace(":", "%3A").Replace(",", "%2C");
}
