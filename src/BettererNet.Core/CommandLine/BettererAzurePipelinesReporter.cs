namespace BettererNet;

/// <summary>
/// Writes a line for each test, and errors for Azure Pipelines. It also adds a summary to the run, which the tab "Extensions"
/// shows.
/// </summary>
/// <param name="output">The log of the job.</param>
/// <param name="baseDirectory">The directory in which the paths of the issues start.</param>
/// <param name="temporaryDirectory">Where to write the summary, <c>$AGENT_TEMPDIRECTORY</c>.</param>
internal sealed class BettererAzurePipelinesReporter(TextWriter output, string baseDirectory, string? temporaryDirectory) : IBettererReporter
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

        if (string.IsNullOrEmpty(temporaryDirectory))
        {
            return;
        }

        try
        {
            // The agent uploads the file later, and cleans this directory after the job.
            var path = Path.Combine(temporaryDirectory, $"betterer-{Guid.NewGuid():N}.md");
            File.WriteAllText(path, BettererMarkdownReporter.Render(suite));
            output.WriteLine($"##vso[task.addattachment type=Distributedtask.Core.Summary;name=Betterer;]{Escape(path)}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Warn($"Cannot write the summary. {error.Message}");
        }
    }

    private void Warn(string message) => output.WriteLine($"##vso[task.logissue type=warning;]{Escape($"Betterer: {message}")}");

    private void Write(IEnumerable<BettererCiError> errors)
    {
        foreach (var error in errors)
        {
            var place = (error.SourcePath is null ? string.Empty : $"sourcepath={EscapeProperty(error.SourcePath)};")
                + (error.Line == 0 ? string.Empty : $"linenumber={error.Line};")
                + (error.Column == 0 ? string.Empty : $"columnnumber={error.Column};");
            output.WriteLine($"##vso[task.logissue type=error;{place}]{Escape($"{error.Title}: {error.Message}")}");
        }
    }

    // As Microsoft's own library for pipeline tasks does it (azure-pipelines-task-lib).
    private static string Escape(string value) => value.Replace("%", "%AZP25").Replace("\r", "%0D").Replace("\n", "%0A");

    private static string EscapeProperty(string value) => Escape(value).Replace("]", "%5D").Replace(";", "%3B");
}
