using System.Globalization;
using Xunit;

namespace BettererNet.Tests;

/// <summary>A test class for a reporter. The runs to report come from the runner, as on the command line.</summary>
public abstract class ReporterTest : TestInDirectory
{
    private protected StringWriter Output { get; } = new();

    private protected void AssertOutput(string expected) =>
        Assert.Equal(expected, Output.ToString().TrimEnd(), ignoreLineEndingDifferences: true);

    /// <summary>Run tests and report how they end, as the command <c>start</c> does, or <c>ci</c> if it is read-only.</summary>
    private protected async Task<BettererSuiteSummary> ReportAsync(
        IBettererReporter reporter, BettererTest[] tests, bool isReadOnly = false, string startCommand = "betterernet start")
    {
        var options = new BettererRunOptions { BaseDirectory = Root, AcceptsNew = true, IsReadOnly = isReadOnly, Finished = reporter.ReportRun };
        var suite = new BettererSuiteSummary(await BettererRunner.RunAsync(tests, ResultsPath, options), startCommand);
        reporter.ReportSuite(suite);
        return suite;
    }

    /// <summary>Report tests that end in every way but an accepted regression, and that fail for every reason.</summary>
    private protected async Task<BettererSuiteSummary> ReportEverythingAsync(IBettererReporter reporter)
    {
        Write(".betterer.results", """
            {
              "version": "3",
              "results": {
                "Async void": 10.5,
                "Console": 0,
                "Installer in MB": 3.5,
                "Layers": [ "App.Order" ],
                "Nullable warnings": { "src/A.cs": [ { "line": 1, "column": 9, "rule": "CS8603", "message": "Possible null reference return." } ] },
                "Seconds to start": 1.5,
                "Suppressions": 4,
                "TODOs": [ "a", "b" ]
              }
            }
            """);
        var known = new BettererIssue("Possible null reference return.") { File = "src/A.cs", Line = 7, Column = 9, Rule = "CS8603" };

        // Reports look the same on every machine, so none of them may show a decimal comma.
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            return await ReportAsync(reporter,
            [
                new("Nullable warnings", _ => [known, known with { File = "src/B.cs", Line = 14, Column = 20 }]) { Owner = "@platform" },
                new("Installer in MB", () => 4.25),
                new("TODOs", () => ["a", "b", "c"]) { Budget = 2 },
                new("Coverage", () => 71.5) { BiggerIsBetter = true, Budget = 80.5 },
                new("Seconds to start", () => 1.5) { Goal = 0.5, Deadline = new(2020, 1, 31) },
                new("Layers", () => ["App.Order", "App.Price"]) { Goal = 0, Deadline = new(2020, 1, 31) },
                new("Hits per line", () => 0 / 0d),
                new("Goto", () => ["Program.Main"]),
                new("Async void", () => 7),
                new("Suppressions", () => 4),
                new("Console", () => 0) { Goal = 0 },
                new("Format", () => 1) { IsSkipped = true },
            ]);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
