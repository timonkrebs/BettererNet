using BettererNet.Cli;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererConsoleReporterTests
{
    [Fact]
    public void PrintsNewIssues_OnRegression()
    {
        var output = new StringWriter();
        var reporter = new BettererConsoleReporter(output);
        var baseline = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("A.cs", 1, 1, 1, "old"));
        var current = BettererFileIssuesSerializer.Instance.Serialize(
            new BettererFileIssues().Add("A.cs", 1, 1, 1, "old").Add("B.cs", 5, 2, 3, "regression"));

        reporter.ReportRun(new BettererRunSummary { Name = "T", Status = BettererRunStatus.Worse, Result = current, Baseline = baseline });

        var text = output.ToString();
        Assert.Contains("B.cs:5:2", text);
        Assert.Contains("regression", text);
        Assert.DoesNotContain("A.cs", text); // the unchanged issue is not listed
    }

    [Fact]
    public void PassingRun_ListsNoIssues()
    {
        var output = new StringWriter();
        var reporter = new BettererConsoleReporter(output);

        reporter.ReportRun(new BettererRunSummary { Name = "T", Status = BettererRunStatus.Same });

        var text = output.ToString();
        Assert.Contains("[same] T", text);
        Assert.DoesNotContain("+", text);
    }

    [Fact]
    public void PassingSuite_SaysOk_WithoutMentioningTheResultsFile()
    {
        var output = new StringWriter();
        var reporter = new BettererConsoleReporter(output);
        var same = new BettererRunSummary { Name = "T", Status = BettererRunStatus.Same };

        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { same } });

        var text = output.ToString();
        Assert.StartsWith("OK: 1 test(s)", text);
        Assert.DoesNotContain("out of date", text);
    }

    [Fact]
    public void OutOfDateResultsFile_FailsTheVerdict_AndSaysWhatToDo()
    {
        var output = new StringWriter();
        var reporter = new BettererConsoleReporter(output);
        var better = new BettererRunSummary { Name = "Analyzer", Status = BettererRunStatus.Better };
        var same = new BettererRunSummary { Name = "Coverage", Status = BettererRunStatus.Same };

        // What a read-only (CI) run reports when a test improved but the baseline was not updated.
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { better, same }, OutOfDateTests = new[] { "Analyzer" } });

        var text = output.ToString();
        Assert.StartsWith("FAILED: 2 test(s) — 1 better, 0 worse", text); // the process exits non-zero, so not "OK"
        Assert.Contains("The results file is out of date for 1 test(s): Analyzer.", text);
        Assert.Contains("Run `betterernet start` and commit the updated results file.", text);
    }

    [Fact]
    public void LongListOfOutOfDateTests_IsCutShort()
    {
        var output = new StringWriter();
        var reporter = new BettererConsoleReporter(output);
        var names = Enumerable.Range(1, 12).Select(i => $"T{i:D2}").ToArray();
        var runs = names.Select(name => new BettererRunSummary { Name = name, Status = BettererRunStatus.New }).ToArray();

        reporter.ReportSuite(new BettererSuiteSummary { Runs = runs, OutOfDateTests = names });

        var text = output.ToString();
        Assert.Contains("for 12 test(s): T01, T02, T03, T04, T05, T06, T07, T08, T09, T10, and 2 more.", text);
        Assert.DoesNotContain("T11", text);
    }

    [Fact]
    public void SurfacesOwnerAndBudgetBreach()
    {
        var output = new StringWriter();
        var reporter = new BettererConsoleReporter(output);
        var current = System.Text.Json.Nodes.JsonValue.Create(15L);

        reporter.ReportRun(new BettererRunSummary
        {
            Name = "Warnings",
            Status = BettererRunStatus.Worse,
            Result = current,
            Owner = "team-platform",
            Budget = 10,
            IsOverBudget = true,
        });

        var text = output.ToString();
        Assert.Contains("owner: team-platform", text);
        Assert.Contains("over budget: 15 exceeds budget of 10", text);
    }
}
