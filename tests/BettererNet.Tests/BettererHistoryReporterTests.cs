using BettererNet.Cli;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererHistoryReporterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task RecordsSnapshot_AndRendersMarkdown()
    {
        var historyPath = Path.Combine(_dir, ".betterer.history.json");
        var reporter = new BettererHistoryReporter(historyPath);
        var result = BettererFileIssuesSerializer.Instance.Serialize(
            new BettererFileIssues().Add("A.cs", 1, 1, 1, "x").Add("A.cs", 2, 1, 1, "y"));
        var run = new BettererRunSummary { Name = "Analyzer", Status = BettererRunStatus.Same, Result = result };

        reporter.ReportRun(run);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { run } });

        var history = await BettererHistory.LoadAsync(historyPath);
        Assert.Single(history.Snapshots);
        Assert.Equal(2, history.Snapshots[0].Counts["Analyzer"]);
        Assert.True(File.Exists(Path.ChangeExtension(historyPath, ".md")));
    }

    [Fact]
    public void TestWithoutAResult_LeavesAGap_InsteadOfAZero()
    {
        var historyPath = Path.Combine(_dir, ".betterer.history.json");
        var suite = new BettererSuiteSummary
        {
            Runs = new[]
            {
                new BettererRunSummary { Name = "Broken", Status = BettererRunStatus.Failed, Error = new FileNotFoundException("no report") },
                new BettererRunSummary { Name = "Off", Status = BettererRunStatus.Skipped },
                new BettererRunSummary { Name = "Fine", Status = BettererRunStatus.Same, Result = System.Text.Json.Nodes.JsonValue.Create(3L) },
            },
        };

        new BettererHistoryReporter(historyPath).ReportSuite(suite);

        Assert.Equal(new[] { "Fine" }, Assert.Single(BettererHistory.Load(historyPath).Snapshots).Counts.Keys);
    }

    [Fact]
    public void AppendsToTheExistingHistory_OnEachRun()
    {
        var historyPath = Path.Combine(_dir, ".betterer.history.json");
        var result = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("A.cs", 1, 1, 1, "x"));
        var suite = new BettererSuiteSummary
        {
            Runs = new[] { new BettererRunSummary { Name = "Analyzer", Status = BettererRunStatus.Same, Result = result } },
        };

        // Each CLI invocation creates a fresh reporter, so the second one must pick up the first's file.
        new BettererHistoryReporter(historyPath).ReportSuite(suite);
        new BettererHistoryReporter(historyPath).ReportSuite(suite);

        var history = BettererHistory.Load(historyPath);
        Assert.Equal(2, history.Snapshots.Count);
        Assert.All(history.Snapshots, snapshot => Assert.Equal(1, snapshot.Counts["Analyzer"]));
    }
}
