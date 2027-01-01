using Xunit;

namespace BettererNet.Tests;

public sealed class BettererAzurePipelinesReporterTests : ReporterTest
{
    private BettererAzurePipelinesReporter Reporter => new(Output, Root, temporaryDirectory: null);

    [Fact]
    public async Task EachFailure_IsAnError()
    {
        await ReportEverythingAsync(Reporter);

        AssertOutput("""
            ##vso[task.logissue type=error;sourcepath=src/B.cs;linenumber=14;columnnumber=20;]Betterer (Nullable warnings): CS8603: Possible null reference return.
            ##vso[task.logissue type=error;]Betterer: Installer in MB got worse: 4.25 instead of 3.5
            ##vso[task.logissue type=error;]Betterer: TODOs is over budget: 3 issue(s) instead of at most 2
            ##vso[task.logissue type=error;]Betterer (TODOs): c
            ##vso[task.logissue type=error;]Betterer: Coverage is over budget: 71.5 instead of at least 80.5
            ##vso[task.logissue type=error;]Betterer: Seconds to start did not meet its goal of 0.5 by 2020-01-31: 1.5
            ##vso[task.logissue type=error;]Betterer: Layers did not meet its goal of 0 by 2020-01-31: 2 issue(s)
            ##vso[task.logissue type=error;]Betterer (Layers): App.Price
            ##vso[task.logissue type=error;]Betterer: Hits per line failed: NaN cannot be compared with other numbers.
            """, start: "##");
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task OutOfDateResultsFile_IsAnError_EvenWithoutASummary(string? temporaryDirectory)
    {
        await RunAsync(new BettererTest("Good", _ => 2));

        await ReportAsync(new BettererAzurePipelinesReporter(Output, Root, temporaryDirectory), [new("Good", _ => 1)], isReadOnly: true);

        AssertOutput("""
              [better] Good: 2 -> 1
            FAILED: 1 test(s), 1 better.
            ##vso[task.logissue type=error;]Betterer: The results file is out of date for 1 test(s): Good. Run `betterernet start` and commit the updated results file.
            """);
    }

    [Fact]
    public void ResultsWithoutATest_AreAWarning()
    {
        Reporter.ReportSuite(new BettererSuiteSummary([], "betterernet start") { Orphans = ["100%"] });

        AssertOutput(
            "##vso[task.logissue type=warning;]Betterer: The results file has results of 1 test(s) that do not exist any more: 100%AZP25. " +
            "If you do not need them, run `betterernet start --update` to remove them.",
            start: "##");
    }

    [Fact]
    public async Task OutsideOfAzurePipelines_APassingRunOnlySaysOk()
    {
        await RunAsync(new BettererTest("Warnings", _ => 3));

        await ReportAsync(Reporter, [new("Warnings", _ => 3)], isReadOnly: true);

        AssertOutput("""
              [same] Warnings: 3
            OK: 1 test(s), 1 same.
            """);
    }

    [Fact]
    public async Task Summary_IsAttachedToTheRun()
    {
        var suite = await ReportAsync(new BettererAzurePipelinesReporter(Output, Root, Root), [new("Warnings", _ => 3)]);

        const string Command = "##vso[task.addattachment type=Distributedtask.Core.Summary;name=Betterer;]";
        var line = ListLines()[^1];
        Assert.StartsWith(Command, line);

        // The agent uploads the file later, so it has to stay, also when the job runs another command.
        await ReportAsync(new BettererAzurePipelinesReporter(TextWriter.Null, Root, Root), [new("Errors", _ => 1)]);
        Assert.Equal(BettererMarkdownReporter.Render(suite), File.ReadAllText(line[Command.Length..]));
    }

    [Fact]
    public async Task SummaryThatCannotBeWritten_IsAWarning()
    {
        await ReportAsync(new BettererAzurePipelinesReporter(Output, Root, PathOf("missing")), [new("Coverage", _ => 3)]);

        Assert.StartsWith("##vso[task.logissue type=warning;]Betterer: Cannot write the summary. ", ListLines()[^1]);
    }

    [Fact]
    public async Task SpecialCharacters_AreEscaped()
    {
        await RecordNothingAsync("100% [x];");

        await ReportAsync(Reporter, [new("100% [x];", _ => [new("100%; [x]\r\ny") { File = "a;b]c%d.cs", Line = 1, Column = 2 }])]);

        // Only the properties end at a semicolon or a bracket, not the message.
        AssertOutput("##vso[task.logissue type=error;sourcepath=a%3Bb%5Dc%AZP25d.cs;linenumber=1;columnnumber=2;]Betterer (100%AZP25 [x];): 100%AZP25; [x]%0D%0Ay", start: "##");
    }

    [Fact]
    public async Task UnknownPositions_AreLeftOut_AndPathsStartAtTheRootOfTheRepository()
    {
        Directory.CreateDirectory(PathOf(".git"));
        Write("tool/A.cs");
        await RecordNothingAsync("T");

        await ReportAsync(
            new BettererAzurePipelinesReporter(Output, PathOf("tool"), temporaryDirectory: null),
            [new("T", _ => [new("no line") { File = "A.cs" }, new("no column") { File = "A.cs", Line = 7 }, new("no file")])]);

        AssertOutput("""
            ##vso[task.logissue type=error;]Betterer (T): no file
            ##vso[task.logissue type=error;sourcepath=tool/A.cs;]Betterer (T): no line
            ##vso[task.logissue type=error;sourcepath=tool/A.cs;linenumber=7;]Betterer (T): no column
            """, start: "##");
    }
}
