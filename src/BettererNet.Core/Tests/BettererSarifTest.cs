namespace BettererNet;

/// <summary>
/// Tracks the results of a SARIF report, the format that most tools for static analysis can write.
/// </summary>
public static class BettererSarifTest
{
    /// <summary>Create a test in which every result of a report is an issue, unless it is suppressed in the source.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="reportPath">The path of the report. A relative one starts at <see cref="BettererRunContext.BaseDirectory"/>.</param>
    /// <param name="levels">
    /// The levels to track: <c>none</c>, <c>note</c>, <c>warning</c> or <c>error</c>. Defaults to the last two.
    /// </param>
    /// <exception cref="ArgumentException">There is no such level, or none at all.</exception>
    public static BettererTest Create(string name, string reportPath, IEnumerable<string>? levels = null)
    {
        // A level that does not exist, or an empty list, matches nothing, which would pass for a perfect result.
        var included = (levels ?? ["warning", "error"]).Select(BettererIssue.CheckLevel).ToHashSet();
        if (included.Count == 0)
        {
            throw new ArgumentException("The list of levels is empty.");
        }

        return new BettererTest(name, context => SarifReport.Read(context.GetFullPath(reportPath)).Results
            .Distinct() // a report can contain the same file several times, for example for each target framework
            .Select(result => result.Issue)
            .Where(issue => included.Contains(issue.Level)));
    }
}
