namespace BettererNet;

/// <summary>
/// Writes a line for each test, and errors for GitHub Actions, which shows them at their place in a pull request. It also adds a
/// summary to the page of the run.
/// </summary>
/// <param name="output">The log of the job.</param>
/// <param name="baseDirectory">The directory in which the paths of the issues start.</param>
/// <param name="summaryPath">The file for the summary, <c>$GITHUB_STEP_SUMMARY</c>.</param>
internal sealed class BettererGitHubActionsReporter(TextWriter output, string baseDirectory, string? summaryPath) : IBettererReporter
{
    public void ReportRun(BettererRunSummary run)
    {
        output.WriteLine(BettererConsoleReporter.Describe(run));
        Write(BettererCiError.Of(run, baseDirectory));
    }

    public void ReportSuite(BettererSuiteSummary suite)
    {
        output.WriteLine(BettererConsoleReporter.Describe(suite));
        Write(BettererCiError.Of(suite));
        if (suite.GetOrphansMessage() is { } message)
        {
            Warn(message);
        }

        if (string.IsNullOrEmpty(summaryPath))
        {
            return;
        }

        try
        {
            File.AppendAllText(summaryPath, BettererMarkdownReporter.Render(suite) + "\n");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Warn($"Cannot write the summary. {error.Message}");
        }
    }

    private void Warn(string message) => output.WriteLine($"::warning title=Betterer::{Escape(message)}");

    private void Write(IEnumerable<BettererCiError> errors)
    {
        foreach (var error in errors)
        {
            var place = (error.SourcePath is null ? string.Empty : $",file={EscapeProperty(error.SourcePath)}")
                + (error.Line == 0 ? string.Empty : $",line={error.Line}")
                + (error.Column == 0 ? string.Empty : $",col={error.Column}");
            output.WriteLine($"::error title={EscapeProperty(error.Title)}{place}::{Escape(error.Message)}");
        }
    }

    // As GitHub's own library for actions does it (@actions/core).
    private static string Escape(string value) => value.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");

    private static string EscapeProperty(string value) => Escape(value).Replace(":", "%3A").Replace(",", "%2C");
}
