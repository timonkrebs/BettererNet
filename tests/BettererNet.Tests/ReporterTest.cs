using System.Globalization;
using Xunit;

namespace BettererNet.Tests;

/// <summary>A test class for a reporter. The runs to report come from the runner, as on the command line.</summary>
public abstract class ReporterTest : TestInDirectory
{
    private protected StringWriter Output { get; } = new();

    /// <summary>Check what the reporter wrote, or only the lines that start like this.</summary>
    private protected void AssertOutput(string expected, string start = "") =>
        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', ListLines().Where(line => line.StartsWith(start, StringComparison.Ordinal))));

    private protected string[] ListLines() => Output.ToString().ReplaceLineEndings("\n").TrimEnd().Split('\n');

    /// <summary>Record that a test found nothing so far.</summary>
    private protected Task RecordNothingAsync(string name) => RunAsync(new BettererTest(name, _ => Array.Empty<string>()));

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

        // Reports look the same on every machine, so none of them may show a decimal comma. It ends with this async method.
        CultureInfo.CurrentCulture = new CultureInfo(string.Empty) { NumberFormat = { NumberDecimalSeparator = "," } };
        return await ReportAsync(reporter,
        [
            new("Nullable warnings", _ => [known, known with { File = "src/B.cs", Line = 14, Column = 20 }]) { Owner = "@platform" },
            new("Installer in MB", _ => 4.25),
            new("TODOs", _ => ["a", "b", "c"]) { Budget = 2 },
            new("Coverage", _ => 71.5) { BiggerIsBetter = true, Budget = 80.5 },
            new("Seconds to start", _ => 1.5) { Goal = 0.5, Deadline = new(2020, 1, 31) },
            new("Layers", _ => ["App.Order", "App.Price"]) { Goal = 0, Deadline = new(2020, 1, 31) },
            new("Hits per line", _ => 0 / 0d),
            new("Goto", _ => ["Program.Main"]),
            new("Async void", _ => 7),
            new("Suppressions", _ => 4),
            new("Console", _ => 0) { Goal = 0 },
            new("Format", _ => 1) { IsSkipped = true },
        ]);
    }
}
