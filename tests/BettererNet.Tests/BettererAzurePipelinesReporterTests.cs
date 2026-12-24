using BettererNet.Cli;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererAzurePipelinesReporterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;
    private readonly StringWriter _output = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private BettererAzurePipelinesReporter Reporter(string? tempDirectory = null) => new(_output, tempDirectory ?? string.Empty, baseDirectory: _dir);

    private string[] Lines() => _output.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void NewIssues_AreErrorsWithTheirPlace()
    {
        var baseline = new BettererFileIssues().Add("A.cs", 1, 1, 1, "old");
        var current = new BettererFileIssues().Add("A.cs", 1, 1, 1, "old").Add("src/B.cs", 9, 3, 2, "CS0103: The name 'x' does not exist");

        Reporter().ReportRun(new BettererRunSummary
        {
            Name = "Warnings",
            Status = BettererRunStatus.Worse,
            Baseline = BettererFileIssuesSerializer.Instance.Serialize(baseline),
            Result = BettererFileIssuesSerializer.Instance.Serialize(current),
        });

        Assert.Equal(
            ["##vso[task.logissue type=error;sourcepath=src/B.cs;linenumber=9;columnnumber=3;]Betterer (Warnings): CS0103: The name 'x' does not exist"],
            Lines());
    }

    [Fact]
    public void SpecialCharacters_AreEscaped()
    {
        var issues = new BettererFileIssues().Add("a;b]c%d.cs", 1, 2, 3, "100%; [x]\r\ny");

        Reporter().ReportRun(new BettererRunSummary
        {
            Name = "T",
            Status = BettererRunStatus.Worse,
            Result = BettererFileIssuesSerializer.Instance.Serialize(issues),
        });

        // Only the properties end at a semicolon or a bracket, not the message.
        Assert.Equal(
            ["##vso[task.logissue type=error;sourcepath=a%3Bb%5Dc%AZP25d.cs;linenumber=1;columnnumber=2;]Betterer (T): 100%AZP25; [x]%0D%0Ay"],
            Lines());
    }

    [Fact]
    public void TestsWithoutNewIssues_SayWhatIsWrong()
    {
        var reporter = Reporter();

        reporter.ReportRun(new BettererRunSummary { Name = "Count", Status = BettererRunStatus.Worse });
        reporter.ReportRun(new BettererRunSummary { Name = "Limit", Status = BettererRunStatus.Worse, Result = 15L, Budget = 10, IsOverBudget = true });
        reporter.ReportRun(new BettererRunSummary { Name = "Late", Status = BettererRunStatus.Expired, Deadline = new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero) });
        reporter.ReportRun(BettererRunSummary.Failed("Broken", new InvalidOperationException("no report")));
        reporter.ReportRun(new BettererRunSummary { Name = "Good", Status = BettererRunStatus.Better });
        reporter.ReportSuite(new BettererSuiteSummary { Runs = [], OutOfDateTests = ["Good"] });

        Assert.Equal(
            [
                "##vso[task.logissue type=error;]Betterer: Count got worse",
                "##vso[task.logissue type=error;]Betterer: Limit is over budget: 15 exceeds the budget of 10",
                "##vso[task.logissue type=error;]Betterer: Late did not meet its goal by its deadline of 2026-01-31",
                "##vso[task.logissue type=error;]Betterer: Broken failed: no report",
                "##vso[task.logissue type=error;]Betterer: The results file is out of date for 1 test(s): Good. Run `betterernet start` and commit the updated results file.",
            ],
            Lines());
    }

    [Fact]
    public void Summary_IsAttachedToTheRun()
    {
        var same = new BettererRunSummary { Name = "Warnings", Status = BettererRunStatus.Same };

        Reporter(tempDirectory: _dir).ReportSuite(new BettererSuiteSummary { Runs = [same] });

        const string Command = "##vso[task.addattachment type=Distributedtask.Core.Summary;name=Betterer;]";
        var line = Assert.Single(Lines());
        Assert.StartsWith(Command, line);

        // The agent uploads the file later, so it has to stay.
        var summary = File.ReadAllText(line[Command.Length..]);
        Assert.Contains("**Result: OK**", summary);
        Assert.Contains("| Warnings | same |", summary);
    }

    [Fact]
    public void OutsideOfAzurePipelines_APassingRunWritesNothing()
    {
        var same = new BettererRunSummary { Name = "Warnings", Status = BettererRunStatus.Same };
        var reporter = Reporter();

        reporter.ReportRun(same);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = [same] });

        Assert.Empty(Lines());
    }
}
