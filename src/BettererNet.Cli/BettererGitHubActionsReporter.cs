namespace BettererNet.Cli;

/// <summary>
/// Reporter for GitHub Actions: emits <c>::error::</c> workflow annotations for every new issue, for other
/// failures and for an out-of-date results file, and appends a markdown summary to the job's step summary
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
    public void ReportRun(BettererRunSummary run) => Write(BettererCiError.Of(run));

    /// <inheritdoc />
    public void ReportSuite(BettererSuiteSummary suite)
    {
        Write(BettererCiError.Of(suite));
        if (string.IsNullOrEmpty(_stepSummaryPath))
        {
            return;
        }

        try
        {
            File.AppendAllText(_stepSummaryPath, BettererMarkdownReporter.Render(suite) + Environment.NewLine);
        }
        catch
        {
            // Best effort: a missing/unwritable step-summary file shouldn't fail the run.
        }
    }

    private void Write(IEnumerable<BettererCiError> errors)
    {
        foreach (var error in errors)
        {
            // With its place, an error lands on the right line in the PR diff.
            var place = error.SourcePath is { } path ? $",file={EscapeProperty(path)},line={error.Line},col={error.Column}" : "";
            _output.WriteLine($"::error title={EscapeProperty(error.Title)}{place}::{Escape(error.Message)}");
        }
    }

    // Escape per the GitHub Actions workflow-command spec.
    private static string Escape(string value) =>
        value.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");

    private static string EscapeProperty(string value) =>
        Escape(value).Replace(":", "%3A").Replace(",", "%2C");
}
