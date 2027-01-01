using Xunit;

namespace BettererNet.Tests;

public sealed class BettererGitHubActionsReporterTests : ReporterTest
{
    private string SummaryPath => PathOf("summary.md");

    private BettererGitHubActionsReporter Reporter => new(Output, Root, SummaryPath);

    [Fact]
    public async Task EachTest_HasALine_AndAFailedOneAnError()
    {
        var suite = await ReportEverythingAsync(Reporter);

        AssertOutput("""
              [worse] Nullable warnings: 1 -> 2 (owner: @platform)
            ::error title=Betterer (Nullable warnings),file=src/B.cs,line=14,col=20::CS8603: Possible null reference return.
              [worse] Installer in MB: 3.5 -> 4.25
            ::error title=Betterer::Installer in MB got worse: 4.25 instead of 3.5
              [worse] TODOs: 2 -> 3
            ::error title=Betterer::TODOs is over budget: 3 issue(s) instead of at most 2
            ::error title=Betterer (TODOs)::c
              [worse] Coverage: 71.5
            ::error title=Betterer::Coverage is over budget: 71.5 instead of at least 80.5
              [expired] Seconds to start: 1.5
            ::error title=Betterer::Seconds to start did not meet its goal of 0.5 by 2020-01-31: 1.5
              [expired] Layers: 1 -> 2
            ::error title=Betterer::Layers did not meet its goal of 0 by 2020-01-31: 2 issue(s)
            ::error title=Betterer (Layers)::App.Price
              [failed] Hits per line
            ::error title=Betterer::Hits per line failed: NaN cannot be compared with other numbers.
              [new] Goto: 1
              [better] Async void: 10.5 -> 7
              [same] Suppressions: 4
              [complete] Console: 0
              [skipped] Format
            FAILED: 12 test(s), 1 new, 1 better, 1 same, 4 worse, 1 complete, 2 expired, 1 skipped, 1 failed.
            """);
        Assert.Equal(BettererMarkdownReporter.Render(suite) + "\n", File.ReadAllText(SummaryPath));
    }

    [Fact]
    public async Task PassingSuite_HasNoErrors_AndSaysOk()
    {
        Write("summary.md", "What the step wrote before.\n");
        await RunAsync(new BettererTest("Coverage", _ => 3));

        await ReportAsync(Reporter, [new("Coverage", _ => 3)], isReadOnly: true);

        AssertOutput("""
              [same] Coverage: 3
            OK: 1 test(s), 1 same.
            """);
        Assert.StartsWith("What the step wrote before.\n## Betterer: OK\n", File.ReadAllText(SummaryPath));
    }

    [Fact]
    public async Task OutOfDateResultsFile_IsAnError_AndFailsTheSummary()
    {
        await RunAsync(new BettererTest("Analyzer", _ => 2));

        await ReportAsync(Reporter, [new("Analyzer", _ => 1)], isReadOnly: true);

        // No test is worse, so without this the job would be red with nothing that explains why.
        AssertOutput("""
              [better] Analyzer: 2 -> 1
            FAILED: 1 test(s), 1 better.
            ::error title=Betterer::The results file is out of date for 1 test(s): Analyzer. Run `betterernet start` and commit the updated results file.
            """);
        var summary = File.ReadAllText(SummaryPath);
        Assert.StartsWith("## Betterer: FAILED\n", summary);
        Assert.Contains("\n| Analyzer | better | 2 -> 1 |\n", summary);
        Assert.Contains("\n- The results file is out of date for 1 test(s): Analyzer.", summary);
    }

    [Fact]
    public void ResultsWithoutATest_AreAWarning()
    {
        Reporter.ReportSuite(new BettererSuiteSummary([], "betterernet start") { Orphans = ["100%"] });

        AssertOutput(
            "::warning title=Betterer::The results file has results of 1 test(s) that do not exist any more: 100%25. " +
            "If you do not need them, run `betterernet start --update` to remove them.",
            start: "::");
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task WithoutASummaryFile_TheErrorsAreStillWritten(string? summaryPath)
    {
        await ReportAsync(new BettererGitHubActionsReporter(Output, Root, summaryPath), [new("Fresh", _ => 1)], isReadOnly: true);

        Assert.StartsWith("::error title=Betterer::The results file is out of date for 1 test(s): Fresh.", ListLines()[^1]);
    }

    // In a container, the variable can name a file that only exists outside, or one of another user. The other reports
    // still have to be written.
    [Theory]
    [InlineData("missing/summary.md")]
    [InlineData("")] // access to the folder itself is denied, too
    public async Task SummaryThatCannotBeWritten_IsAWarning(string path)
    {
        await ReportAsync(new BettererGitHubActionsReporter(Output, Root, PathOf(path)), [new("Coverage", _ => 3)]);

        Assert.StartsWith("::warning title=Betterer::Cannot write the summary. ", ListLines()[^1]);
    }

    [Fact]
    public async Task LongListOfNewIssues_IsNotCutShort()
    {
        await RecordNothingAsync("Layers");

        await ReportAsync(Reporter, [new("Layers", _ => Enumerable.Range(1, 12).Select(i => $"T{i:D2}"))]);

        Assert.Equal(12, ListLines().Count(line => line.StartsWith("::error")));
    }

    [Fact]
    public async Task SpecialCharacters_AreEscaped()
    {
        await RecordNothingAsync("100% x: never, ever");

        await ReportAsync(Reporter, [new("100% x: never, ever", _ => [new("50%: a, b\r\n::c") { File = "C:/a,b%.cs", Line = 1, Column = 2 }])]);

        // Only the properties end at a colon or a comma, not the message.
        AssertOutput("::error title=Betterer (100%25 x%3A never%2C ever),file=C%3A/a%2Cb%25.cs,line=1,col=2::50%25: a, b%0D%0A::c", start: "::");
    }

    [Fact]
    public async Task UnknownPositions_AreLeftOut()
    {
        await RecordNothingAsync("T");

        await ReportAsync(Reporter, [new("T", _ => [new("no line") { File = "A.cs" }, new("no column") { File = "A.cs", Line = 7 }, new("no file")])]);

        AssertOutput("""
            ::error title=Betterer (T)::no file
            ::error title=Betterer (T),file=A.cs::no line
            ::error title=Betterer (T),file=A.cs,line=7::no column
            """, start: "::");
    }

    [Theory]
    [InlineData("""{ "type": "regex", "pattern": "class", "includes": ["*.cs"] }""", "tool/A.cs,line=1,col=1::class")]
    [InlineData("""{ "type": "regex", "pattern": "class", "includes": ["*.cs"], "directory": ".." }""", "A.cs,line=1,col=1::class")]
    [InlineData("""{ "type": "regex", "pattern": "class", "includes": ["*.cs"], "directory": "../src", "owner": "team" }""", "src/A.cs,line=1,col=1::class")]
    [InlineData("""{ "type": "sarif", "report": "a.sarif" }""", "tool/A.cs,line=1::x")]
    [InlineData("""{ "type": "format", "report": "format.json" }""", "tool/A.cs,line=1,col=1::IDE0001: x")]
    [InlineData("""{ "type": "coverage", "report": "coverage.xml" }""", "src/A.cs,line=1::Uncovered line")] // the report names the directory
    public async Task Paths_StartWhereTheTestSays(string test, string expected)
    {
        // The same file name exists in several places, so a wrong start names another file.
        Directory.CreateDirectory(PathOf(".git"));
        Write("A.cs", "class A;");
        Write("src/A.cs", "class A;");
        Write("tool/A.cs", "class A;");
        Write("tool/a.sarif", """
            { "version": "2.1.0", "runs": [ { "results": [ { "message": { "text": "x" },
              "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "A.cs" }, "region": { "startLine": 1 } } } ] } ] } ] }
            """);
        Write("tool/format.json", """
            [ { "FilePath": "A.cs", "FileChanges": [ { "LineNumber": 1, "CharNumber": 1, "DiagnosticId": "IDE0001", "FormatDescription": "x" } ] } ]
            """);
        Write("tool/coverage.xml", $"""
            <coverage><sources><source>{PathOf("src")}</source></sources><packages><package><classes>
              <class filename="A.cs"><lines><line number="1" hits="0"/></lines></class>
            </classes></package></packages></coverage>
            """);
        Write("tool/.betterer.results", """{ "version": "3", "results": { "T": {} } }""");
        var (tests, resultsPath) = BettererConfigFile.Load(Write("tool/betterer.json", $$"""{ "tests": { "T": {{test}} } }"""));
        var reporter = new BettererGitHubActionsReporter(Output, PathOf("tool"), summaryPath: null);

        await BettererRunner.RunAsync(tests, resultsPath, new BettererRunOptions { BaseDirectory = PathOf("tool"), Finished = reporter.ReportRun });

        AssertOutput($"::error title=Betterer (T),file={expected}", start: "::");
    }
}
