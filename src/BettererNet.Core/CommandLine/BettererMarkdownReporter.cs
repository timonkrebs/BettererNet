using System.Text;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>Writes a summary in Markdown to a file, for example for a comment on a pull request.</summary>
internal sealed partial class BettererMarkdownReporter(string path) : IBettererReporter
{
    private const int MaxIssuesShown = 50;

    public void ReportSuite(BettererSuiteSummary suite)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Render(suite));
    }

    /// <summary>The summary itself, which the reporters for CI systems use too.</summary>
    internal static string Render(BettererSuiteSummary suite)
    {
        var markdown = new StringBuilder();
        markdown.Append($"## Betterer: {(suite.IsFailure ? "FAILED" : "OK")}\n\n| Test | Status | Result |\n| --- | --- | --- |\n");
        foreach (var run in suite.Runs)
        {
            markdown.Append($"| {Escape(run.Test.Name)} | {BettererConsoleReporter.NameOf(run.Status)} | {BettererConsoleReporter.DescribeChange(run)} |\n");
        }

        var failures = suite.Runs.Where(run => run.IsFailure).ToList();
        AppendList(failures.Select(run => $"**{Escape(run.Test.Name)}** {Escape(run.Reason!)}")
            .Concat((suite.GetOutOfDateMessage(Escape) ?? suite.GetOrphansMessage(Escape)) is { } message ? [message] : []));

        var issues = failures.SelectMany(run => run.NewIssues, (run, issue) => $"{Code(issue.ToString())} ({Escape(run.Test.Name)})").ToList();
        if (issues.Count > 0)
        {
            markdown.Append("\n### New issues\n");
            AppendList(issues.Take(MaxIssuesShown).Concat(issues.Count > MaxIssuesShown ? [$"... and {issues.Count - MaxIssuesShown} more"] : []));
        }

        return markdown.ToString();

        void AppendList(IEnumerable<string> items)
        {
            var lines = string.Concat(items.Select(item => $"- {item}\n"));
            markdown.Append(lines.Length > 0 ? $"\n{lines}" : string.Empty);
        }
    }

    // Names and messages contain types such as List<string>, which would pass for HTML, and a | would start a new column.
    // An invisible space keeps GitHub from taking @media for the name of somebody to notify.
    private static string Escape(string text) =>
        SpecialCharacter().Replace(text.ReplaceLineEndings(" "), @"\$0").Replace("@", "@&#8203;");

    // As code, because a line number such as :100: would become an emoji.
    private static string Code(string text)
    {
        text = text.ReplaceLineEndings(" ");
        var fence = new string('`', Backticks().Matches(text).Select(match => match.Length).DefaultIfEmpty().Max() + 1);
        var space = text.StartsWith('`') || text.EndsWith('`') ? " " : string.Empty;
        return $"{fence}{space}{text}{space}{fence}";
    }

    [GeneratedRegex(@"[\\`*_\[\]<>|&~]")]
    private static partial Regex SpecialCharacter();

    [GeneratedRegex("`+")]
    private static partial Regex Backticks();
}
