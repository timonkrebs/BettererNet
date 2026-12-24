namespace BettererNet.Cli;

/// <summary>
/// Reporter for Azure Pipelines: logs an error for every new issue, for other failures and for an
/// out-of-date results file (<c>##vso[task.logissue]</c>), and attaches a markdown summary to the run,
/// which the tab "Extensions" shows.
/// </summary>
public sealed class BettererAzurePipelinesReporter : IBettererReporter
{
    private readonly TextWriter _output;
    private readonly string? _tempDirectory;
    private readonly string _baseDirectory;

    /// <summary>Create the reporter.</summary>
    /// <param name="output">Where the commands are written. Defaults to standard output.</param>
    /// <param name="tempDirectory">Where the summary is written. Defaults to <c>$AGENT_TEMPDIRECTORY</c>.</param>
    /// <param name="baseDirectory">The directory that the paths in the results are relative to. Defaults to the current one.</param>
    public BettererAzurePipelinesReporter(TextWriter? output = null, string? tempDirectory = null, string? baseDirectory = null)
    {
        _output = output ?? Console.Out;
        _tempDirectory = tempDirectory ?? Environment.GetEnvironmentVariable("AGENT_TEMPDIRECTORY");
        _baseDirectory = baseDirectory ?? Directory.GetCurrentDirectory();
    }

    /// <inheritdoc />
    public void ReportRun(BettererRunSummary run) => Write(BettererCiError.Of(run, _baseDirectory));

    /// <inheritdoc />
    public void ReportSuite(BettererSuiteSummary suite)
    {
        Write(BettererCiError.Of(suite));
        if (string.IsNullOrEmpty(_tempDirectory))
        {
            return;
        }

        try
        {
            // The agent uploads the file later, and cleans this directory after the job.
            var path = Path.Combine(_tempDirectory, $"betterer-{Guid.NewGuid():N}.md");
            File.WriteAllText(path, BettererMarkdownReporter.Render(suite));
            _output.WriteLine($"##vso[task.addattachment type=Distributedtask.Core.Summary;name=Betterer;]{Escape(path)}");
        }
        catch
        {
            // Best effort: the run shouldn't fail because of its summary.
        }
    }

    private void Write(IEnumerable<BettererCiError> errors)
    {
        foreach (var error in errors)
        {
            var place = error.SourcePath is { } path ? $"sourcepath={EscapeProperty(path)};linenumber={error.Line};columnnumber={error.Column};" : "";
            _output.WriteLine($"##vso[task.logissue type=error;{place}]{Escape($"{error.Title}: {error.Message}")}");
        }
    }

    // Escape like Microsoft's library for pipeline tasks (azure-pipelines-task-lib).
    private static string Escape(string value) =>
        value.Replace("%", "%AZP25").Replace("\r", "%0D").Replace("\n", "%0A");

    private static string EscapeProperty(string value) =>
        Escape(value).Replace("]", "%5D").Replace(";", "%3B");
}
