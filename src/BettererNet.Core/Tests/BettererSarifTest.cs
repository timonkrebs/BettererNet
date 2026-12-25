namespace BettererNet;

/// <summary>
/// Factory for tests backed by a SARIF report (the standard static-analysis output format, emitted
/// by Roslyn analyzers via <c>-warnaserror</c>/<c>--report</c>, .NET format, and many other tools).
/// Importing SARIF turns any analyzer's findings into a Betterer file test.
/// </summary>
public static class BettererSarifTest
{
    private static readonly string[] Levels = ["none", "note", "warning", "error"];

    private static readonly HashSet<string> DefaultLevels = new(StringComparer.OrdinalIgnoreCase) { "warning", "error" };

    /// <summary>
    /// Create a test from a SARIF (2.1.0) report. Results are kept when their level is in
    /// <paramref name="levels"/> and they are not suppressed in the source.
    /// </summary>
    /// <param name="name">The key the result is stored under in the results file.</param>
    /// <param name="sarifReportPath">Path of the report.</param>
    /// <param name="levels">
    /// The levels to track: <c>none</c>, <c>note</c>, <c>warning</c> or <c>error</c>. Defaults to the last two.
    /// </param>
    /// <param name="goal">Optional predicate that marks the test complete once it holds (e.g. <see cref="BettererFileTest.NoIssues"/>).</param>
    /// <param name="deadline">Optional date after which the test fails until the goal is met.</param>
    /// <param name="baseDirectory">
    /// Absolute paths in the report are stored relative to this directory, so that the results file fits
    /// every machine. Defaults to the directory of the report.
    /// </param>
    /// <exception cref="ArgumentException">A level does not exist.</exception>
    public static BettererTest<BettererFileIssues> Create(
        string name,
        string sarifReportPath,
        ISet<string>? levels = null,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        string? baseDirectory = null)
    {
        // A level that does not exist matches nothing, which would look like a report without issues.
        if (levels?.FirstOrDefault(level => !Levels.Contains(level, StringComparer.OrdinalIgnoreCase)) is { } unknown)
        {
            throw new ArgumentException($"Test '{name}': '{unknown}' is not a level. Expected: {string.Join(", ", Levels)}.");
        }

        var included = levels ?? DefaultLevels;
        var root = Path.GetFullPath(baseDirectory ?? Path.GetDirectoryName(Path.GetFullPath(sarifReportPath))!);
        return BettererFileTest.Create(
            name,
            () => Parse(sarifReportPath, included, root),
            goal,
            deadline);
    }

    private static BettererFileIssues Parse(string reportPath, ISet<string> levels, string baseDirectory)
    {
        var issues = new BettererFileIssues { BaseDirectory = baseDirectory };
        foreach (var result in SarifReport.Read(reportPath))
        {
            // Results without a file location can't be tracked per file.
            if (levels.Contains(result.Level) && result.File is { } file)
            {
                issues.Add(file, result.Line, result.Column, result.Length, result.Message);
            }
        }

        return issues;
    }
}
