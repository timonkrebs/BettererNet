using BettererNet.Cli;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererMarkdownReporterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void WritesSummary_WithVerdictTableAndNewIssues()
    {
        var path = Path.Combine(_dir, "betterer.md");
        var reporter = new BettererMarkdownReporter(path);
        var baseline = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("A.cs", 1, 1, 1, "old"));
        var current = BettererFileIssuesSerializer.Instance.Serialize(
            new BettererFileIssues().Add("A.cs", 1, 1, 1, "old").Add("B.cs", 7, 2, 3, "regression"));
        var worse = new BettererRunSummary { Name = "Analyzer", Status = BettererRunStatus.Worse, Result = current, Baseline = baseline };
        var same = new BettererRunSummary { Name = "Coverage", Status = BettererRunStatus.Same };

        reporter.ReportRun(worse);
        reporter.ReportRun(same);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { worse, same } });

        var markdown = File.ReadAllText(path);
        Assert.Contains("FAILED", markdown);
        Assert.Contains("| Analyzer | worse |", markdown);
        Assert.Contains("| Coverage | same |", markdown);
        Assert.Contains("### New issues", markdown);
        Assert.Contains("B.cs:7", markdown);
        Assert.Contains("regression", markdown);
    }

    [Fact]
    public void OutOfDateResultsFile_IsReportedAsFailed_WithTheWayToFixIt()
    {
        var path = Path.Combine(_dir, "betterer.md");
        var reporter = new BettererMarkdownReporter(path);
        var better = new BettererRunSummary { Name = "Analyzer", Status = BettererRunStatus.Better };
        var same = new BettererRunSummary { Name = "Coverage", Status = BettererRunStatus.Same };

        reporter.ReportRun(better);
        reporter.ReportRun(same);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { better, same }, OutOfDateTests = new[] { "Analyzer" } });

        var markdown = File.ReadAllText(path);
        Assert.Contains("**Result: FAILED** — the results file is out of date.", markdown);
        Assert.DoesNotContain("something got worse", markdown);
        Assert.Contains("The results file is out of date for 1 test(s): Analyzer.", markdown);
        Assert.Contains("Run `betterernet start` and commit the updated results file.", markdown);
        Assert.Contains("| Analyzer | better |", markdown);
    }

    [Fact]
    public void PassingSuite_IsReportedAsOk()
    {
        var path = Path.Combine(_dir, "betterer.md");
        var reporter = new BettererMarkdownReporter(path);
        var same = new BettererRunSummary { Name = "Coverage", Status = BettererRunStatus.Same };

        reporter.ReportRun(same);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { same } });

        var markdown = File.ReadAllText(path);
        Assert.Contains("**Result: OK** — no regressions.", markdown);
        Assert.DoesNotContain("out of date", markdown);
    }
}
