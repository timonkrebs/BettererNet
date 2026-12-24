using BettererNet.Cli;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererGitHubActionsReporterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void EmitsErrorAnnotationsAndStepSummary()
    {
        var output = new StringWriter();
        var summaryPath = Path.Combine(_dir, "summary.md");
        var reporter = new BettererGitHubActionsReporter(output, summaryPath);

        var worse = new BettererRunSummary { Name = "BadTest", Status = BettererRunStatus.Worse };
        var same = new BettererRunSummary { Name = "GoodTest", Status = BettererRunStatus.Same };
        reporter.ReportRun(worse);
        reporter.ReportRun(same);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { worse, same } });

        var annotations = output.ToString();
        Assert.Contains("::error", annotations);
        Assert.Contains("BadTest got worse", annotations);
        Assert.DoesNotContain("GoodTest", annotations); // passing tests get no error annotation

        var summary = File.ReadAllText(summaryPath);
        Assert.Contains("FAILED", summary);
        Assert.Contains("| BadTest | worse |", summary);
        Assert.Contains("| GoodTest | same |", summary);
    }

    [Fact]
    public void PassingSuite_HasNoAnnotations_AndAnOkSummary()
    {
        var output = new StringWriter();
        var summaryPath = Path.Combine(_dir, "summary.md");
        var reporter = new BettererGitHubActionsReporter(output, summaryPath);
        var same = new BettererRunSummary { Name = "GoodTest", Status = BettererRunStatus.Same };

        reporter.ReportRun(same);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { same } });

        Assert.Empty(output.ToString());
        Assert.Contains("**Result: OK**", File.ReadAllText(summaryPath));
    }

    [Fact]
    public void OutOfDateResultsFile_GetsAnAnnotation_AndAFailedSummary()
    {
        var output = new StringWriter();
        var summaryPath = Path.Combine(_dir, "summary.md");
        var reporter = new BettererGitHubActionsReporter(output, summaryPath);
        var better = new BettererRunSummary { Name = "Analyzer", Status = BettererRunStatus.Better };

        // No test is worse, so without this the job would be red with nothing explaining why.
        reporter.ReportRun(better);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { better }, OutOfDateTests = new[] { "Analyzer" } });

        var annotation = Assert.Single(output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.StartsWith("::error title=Betterer::The results file is out of date for 1 test(s): Analyzer.", annotation);
        Assert.Contains("betterernet start", annotation);

        var summary = File.ReadAllText(summaryPath);
        Assert.Contains("**Result: FAILED**", summary);
        Assert.DoesNotContain("Result: OK", summary);
        Assert.Contains("The results file is out of date for 1 test(s): Analyzer.", summary);
        Assert.Contains("| Analyzer | better |", summary);
    }

    [Fact]
    public void OutOfDateAnnotation_IsEmitted_WithoutAStepSummaryFile()
    {
        var output = new StringWriter();
        var reporter = new BettererGitHubActionsReporter(output, stepSummaryPath: string.Empty);
        var created = new BettererRunSummary { Name = "Fresh", Status = BettererRunStatus.New };

        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { created }, OutOfDateTests = new[] { "Fresh" } });

        Assert.Contains("::error title=Betterer::The results file is out of date for 1 test(s): Fresh.", output.ToString());
    }

    [Fact]
    public void EmitsPerIssueAnnotations_ForNewFileIssues()
    {
        var output = new StringWriter();
        var reporter = new BettererGitHubActionsReporter(output);
        var baseline = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("A.cs", 1, 1, 1, "old"));
        var current = BettererFileIssuesSerializer.Instance.Serialize(
            new BettererFileIssues().Add("A.cs", 1, 1, 1, "old").Add("B.cs", 9, 3, 2, "NEW issue"));

        reporter.ReportRun(new BettererRunSummary { Name = "T", Status = BettererRunStatus.Worse, Result = current, Baseline = baseline });

        var annotations = output.ToString();
        Assert.Contains("file=B.cs", annotations);
        Assert.Contains("line=9", annotations);
        Assert.Contains("NEW issue", annotations);
        Assert.DoesNotContain("old", annotations); // the unchanged issue is not re-reported
    }

    [Fact]
    public void Paths_StartAtTheRootOfTheRepository()
    {
        // betterer.json is in `tool`, so the paths in the results start there.
        Directory.CreateDirectory(Path.Combine(_dir, ".git"));
        Directory.CreateDirectory(Path.Combine(_dir, "tool", "src"));
        File.WriteAllText(Path.Combine(_dir, "tool", "src", "A.cs"), "");
        File.WriteAllText(Path.Combine(_dir, "B.cs"), "");
        var issues = new BettererFileIssues().Add("../B.cs", 1, 1, 1, "x").Add("missing.cs", 1, 1, 1, "x").Add("src/A.cs", 1, 1, 1, "x");
        var output = new StringWriter();

        new BettererGitHubActionsReporter(output, stepSummaryPath: string.Empty, baseDirectory: Path.Combine(_dir, "tool")).ReportRun(new BettererRunSummary
        {
            Name = "No x: never, ever",
            Status = BettererRunStatus.Worse,
            Result = BettererFileIssuesSerializer.Instance.Serialize(issues),
        });

        Assert.Equal(
            [
                "::error title=Betterer (No x%3A never%2C ever),file=B.cs,line=1,col=1::x",
                "::error title=Betterer (No x%3A never%2C ever),file=missing.cs,line=1,col=1::x",
                "::error title=Betterer (No x%3A never%2C ever),file=tool/src/A.cs,line=1,col=1::x",
            ],
            output.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }
}
