using Xunit;

namespace BettererNet.Tests;

public sealed class BettererConsoleReporterTests : ReporterTest
{
    private BettererConsoleReporter Reporter => new(Output);

    [Fact]
    public async Task EachTest_HasALine_AndAFailedOneItsReason()
    {
        await ReportEverythingAsync(Reporter);

        AssertOutput("""
              [worse] Nullable warnings: 1 -> 2 (owner: @platform)
                  got worse: 1 new issue(s)
                  + src/B.cs:14:20 CS8603: Possible null reference return.
              [worse] Installer in MB: 3.5 -> 4.25
                  got worse: 4.25 instead of 3.5
              [worse] TODOs: 2 -> 3
                  is over budget: 3 issue(s) instead of at most 2
                  + c
              [worse] Coverage: 71.5
                  is over budget: 71.5 instead of at least 80.5
              [expired] Seconds to start: 1.5
                  did not meet its goal of 0.5 by 2020-01-31: 1.5
              [expired] Layers: 1 -> 2
                  did not meet its goal of 0 by 2020-01-31: 2 issue(s)
                  + App.Price
              [failed] Hits per line
                  failed: NaN cannot be compared with other numbers.
              [new] Goto: 1
              [better] Async void: 10.5 -> 7
              [same] Suppressions: 4
              [complete] Console: 0
              [skipped] Format
            FAILED: 12 test(s), 1 new, 1 better, 1 same, 4 worse, 1 complete, 2 expired, 1 skipped, 1 failed.
            """);
    }

    // The reporters for CI systems write this line, too. There, the second half could pass for a command.
    [Fact]
    public async Task NameWithALineBreak_StillHasOneLine()
    {
        Reporter.ReportRun(await RunAsync(new BettererTest("Size\n::error::of A", _ => 1) { Owner = "me\r\nyou" }));

        AssertOutput("  [new] Size ::error::of A: 1 (owner: me you)");
    }

    [Fact]
    public async Task FunctionThatThrows_IsShownWithItsPlace()
    {
        var error = new ErrorOfAScript();

        await ReportAsync(Reporter, [new("Size", double (_) => throw error)]);

        AssertOutput("""
              [failed] Size
                  failed: Sequence contains no elements
                     at Program.<<Main>$>g__Measure|0_0(String text) in /repo/betterer.cs:line 17
            FAILED: 1 test(s), 1 failed.
            """);
    }

    private sealed class ErrorOfAScript() : Exception("Sequence contains no elements")
    {
        public override string StackTrace => string.Join(
            Environment.NewLine,
            "   at System.Linq.ThrowHelper.ThrowNoElementsException()",
            "   at Program.<<Main>$>g__Measure|0_0(String text) in /repo/betterer.cs:line 17",
            "   at BettererNet.BettererRunner.MeasureAsync(BettererTest test) in /_/src/BettererNet.Core/BettererRunner.cs:line 71");
    }

    [Fact]
    public async Task PassingSuite_SaysOk_WithoutMentioningTheResultsFile()
    {
        await RunAsync(new BettererTest("Coverage", _ => 3));

        await ReportAsync(Reporter, [new("Coverage", _ => 3)], isReadOnly: true);

        AssertOutput("""
              [same] Coverage: 3
            OK: 1 test(s), 1 same.
            """);
    }

    [Fact]
    public async Task OutOfDateResultsFile_FailsTheVerdict_AndSaysWhatToDo()
    {
        await RunAsync(new BettererTest("Analyzer", _ => 2));
        await RunAsync(new BettererTest("Coverage", _ => 3));

        await ReportAsync(Reporter, [new("Analyzer", _ => 1), new("Coverage", _ => 3)], isReadOnly: true);

        AssertOutput("""
              [better] Analyzer: 2 -> 1
              [same] Coverage: 3
            FAILED: 2 test(s), 1 better, 1 same.
            The results file is out of date for 1 test(s): Analyzer. Run `betterernet start` and commit the updated results file.
            """);
    }

    [Theory]
    [InlineData(10, "T10")]
    [InlineData(12, "T10, and 2 more")]
    public async Task LongListOfOutOfDateTests_IsCutShort(int count, string end)
    {
        var tests = Enumerable.Range(1, count).Select(i => new BettererTest($"T{i:D2}", _ => i)).ToArray();

        await ReportAsync(Reporter, tests, isReadOnly: true, startCommand: "dotnet betterer.cs -- start");

        Assert.EndsWith(
            $"FAILED: {count} test(s), {count} new.\n" +
            $"The results file is out of date for {count} test(s): T01, T02, T03, T04, T05, T06, T07, T08, T09, {end}. " +
            "Run `dotnet betterer.cs -- start` and commit the updated results file.\n",
            Output.ToString().ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(10, "+ T10")]
    [InlineData(12, "+ T10\n      ... and 2 more")]
    public async Task LongListOfNewIssues_IsCutShort(int count, string end)
    {
        await RecordNothingAsync("Layers");

        Reporter.ReportRun(await RunAsync(new BettererTest("Layers", _ => Enumerable.Range(1, count).Select(i => $"T{i:D2}"))));

        Assert.EndsWith($"      + T09\n      {end}\n", Output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task BetterNumberInAMessage_IsMentioned_BecauseTheCountIsTheSame()
    {
        await RunAsync(Complexity(14));

        Reporter.ReportRun(await RunAsync(Complexity(12)));

        AssertOutput("  [better] Complexity: 1, with better numbers in the messages");

        static BettererTest Complexity(int number) => new("Complexity", _ => [new($"Reduce it from {number} to the 10 allowed.") { Rule = "S3776" }]);
    }

    [Fact]
    public async Task AcceptedRegression_IsNoFailure()
    {
        await RunAsync(new BettererTest("Layers", _ => ["App.Order"]));

        Reporter.ReportRun(await RunAsync(new BettererTest("Layers", _ => ["App.Order", "App.Price"]), update: true));

        AssertOutput("  [updated] Layers: 1 -> 2");
    }
}
