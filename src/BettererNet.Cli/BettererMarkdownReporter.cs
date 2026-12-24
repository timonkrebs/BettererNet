using System.Text;

namespace BettererNet.Cli;

/// <summary>
/// Writes a markdown summary of the run (verdict, per-test table, and the new issues on a
/// regression) to a file. Intended to be posted as a PR comment by CI, e.g.
/// <c>gh pr comment --body-file betterer.md</c> or a sticky-comment action.
/// </summary>
public sealed class BettererMarkdownReporter : IBettererReporter
{
    private const int MaxIssuesShown = 50;

    private readonly string _path;
    private readonly List<BettererRunSummary> _runs = new();

    /// <summary>Create a reporter that writes the markdown summary to <paramref name="path"/>.</summary>
    public BettererMarkdownReporter(string path) => _path = path;

    /// <inheritdoc />
    public void ReportRun(BettererRunSummary run) => _runs.Add(run);

    /// <inheritdoc />
    public void ReportSuite(BettererSuiteSummary suite)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_path, Render(suite));
    }

    /// <summary>The summary itself, which the reporters for CI systems use too.</summary>
    internal static string Render(BettererSuiteSummary suite)
    {
        var markdown = new StringBuilder();
        markdown.AppendLine("## Betterer");
        markdown.AppendLine();
        markdown.AppendLine(
            suite.IsFailure ? "**Result: FAILED** — something got worse."
            : suite.IsOutOfDate ? "**Result: FAILED** — the results file is out of date."
            : "**Result: OK** — no regressions.");
        markdown.AppendLine();
        if (suite.IsOutOfDate)
        {
            markdown.AppendLine($"{BettererOutOfDateMessage.Describe(suite)} {BettererOutOfDateMessage.Hint}");
            markdown.AppendLine();
        }

        markdown.AppendLine("| Test | Status |");
        markdown.AppendLine("| --- | --- |");
        foreach (var run in suite.Runs)
        {
            markdown.AppendLine($"| {run.Name} | {run.Status.ToString().ToLowerInvariant()} |");
        }

        var newIssues = suite.Runs
            .SelectMany(run => BettererRunDiff.NewIssues(run).Select(item => (Test: run.Name, item.File, item.Issue)))
            .ToList();

        if (newIssues.Count > 0)
        {
            markdown.AppendLine();
            markdown.AppendLine("### New issues");
            foreach (var (test, file, issue) in newIssues.Take(MaxIssuesShown))
            {
                markdown.AppendLine($"- `{file}:{issue.Line}` ({test}) — {issue.Message}");
            }

            if (newIssues.Count > MaxIssuesShown)
            {
                markdown.AppendLine($"- ... and {newIssues.Count - MaxIssuesShown} more");
            }
        }

        return markdown.ToString();
    }
}
