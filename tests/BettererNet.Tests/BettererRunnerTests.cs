using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRunnerTests : TestInDirectory
{
    public static TheoryData<BettererTest> Measurements => new()
    {
        new("fraction", _ => 0.1 + 0.2),
        new("huge number", _ => -1e300),
        new("names", _ => ["b", "a", "b"]),
        new("issues", _ => [new("late") { File = "A.cs", Line = 10, Column = 5, Rule = "CS1", Level = "note" }, new("early") { File = "A.cs", Line = 1 }, new("z")]),

        // A SARIF result can have a line, but no file.
        new("lines without a file", _ => [new("x") { Line = 1 }, new("x") { Line = 2 }]),

        // A regex test cuts off long matches, also in the middle of an emoji.
        new("half an emoji", _ => [new("TODO \ud83d...") { File = "A.cs" }]),
    };

    private BettererRunOptions Options => new() { BaseDirectory = Root, AcceptsNew = true };

    private string AllRecorded => string.Join(", ", BettererResultsFile.Read(ResultsPath).Select(result => $"{result.Key}: {result.Value}"));

    [Theory]
    [InlineData(false, "", "better: 2, done: 0, new: 7, other: 8, same: 3, skipped: 4, unknown: {\"x\":1}, worse: 1")]
    [InlineData(true, "new, better", "better: 5, done: 0, other: 8, same: 3, skipped: 4, unknown: {\"x\":1}, worse: 1")]
    public async Task Run_RecordsWhatIsNewOrBetter_OrSaysThatTheFileIsOutOfDate(bool isReadOnly, string outOfDate, string recorded)
    {
        const string before = """{ "version": "3", "results": { "better": 5, "same": 3, "worse": 1, "done": 0, "skipped": 4, "unknown": { "x": 1 }, "other": 8 } }""";
        Write(".betterer.results", before);

        var runs = await BettererRunner.RunAsync(
            [
                new("new", _ => 7),
                new("better", _ => 2),
                new("same", _ => 3),
                new("worse", _ => 9),
                new("done", _ => 0) { Goal = 0 },
                new("skipped", double (_) => throw new InvalidOperationException("It was measured.")) { IsSkipped = true },
                new("unknown", _ => 1),
            ],
            ResultsPath,
            Options with { IsReadOnly = isReadOnly });

        Assert.Equal(
            ["new: ->7 New", "better: 5->2 Better", "same: 3->3 Same", "worse: 1->9 Worse", "done: 0->0 Complete", "skipped: -> Skipped", "unknown: -> Failed"],
            runs.Select(run => $"{run.Test.Name}: {run.Baseline}->{run.Result} {run.Status}"));
        Assert.Equal(outOfDate, string.Join(", ", runs.Where(run => run.IsOutOfDate).Select(run => run.Test.Name)));
        Assert.Equal(recorded, AllRecorded);
        Assert.Equal(isReadOnly, before == await File.ReadAllTextAsync(ResultsPath));
    }

    [Theory]
    [MemberData(nameof(Measurements))]
    public async Task MeasuringTheSameAgain_IsSame_AndLeavesTheFileAlone(BettererTest test)
    {
        var first = await RunAsync(test);
        var recorded = await File.ReadAllTextAsync(ResultsPath);

        var second = await RunAsync(test);

        Assert.Equal((BettererRunStatus.New, BettererRunStatus.Same), (first.Status, second.Status));
        Assert.Equal(recorded, await File.ReadAllTextAsync(ResultsPath));
    }

    // Otherwise, the number could go up again.
    [Fact]
    public async Task BetterNumberInAMessage_IsRecorded_ButNotTheLineOfOtherCode()
    {
        Assert.Equal("New", await RunWithAsync("Method has 9 parameters, which is greater than the 7 authorized."));
        Assert.Equal("Better", await RunWithAsync("Method has 8 parameters, which is greater than the 7 authorized."));
        Assert.Equal("Same", await RunWithAsync("Method has 8 parameters, which is greater than the 7 authorized."));
        Assert.Equal("Worse", await RunWithAsync("Method has 9 parameters, which is greater than the 7 authorized."));
        Assert.Equal("A.cs:3 S107: Method has 8 parameters, which is greater than the 7 authorized.", ((BettererIssues)Recorded("t")!).All.Single().ToString());

        await RunWithAsync("This branch duplicates the one on line 7.", update: true);
        Assert.Equal("Same", await RunWithAsync("This branch duplicates the one on line 8."));
        Assert.Equal("A.cs:3 S107: This branch duplicates the one on line 7.", ((BettererIssues)Recorded("t")!).All.Single().ToString());

        async Task<string> RunWithAsync(string message, bool update = false) =>
            (await RunAsync(new("t", _ => [new(message) { File = "A.cs", Line = 3, Rule = "S107" }]), update)).Status.ToString();
    }

    [Theory]
    [InlineData(null, "Same")]
    [InlineData(1.0, "Complete")]
    public async Task MovedIssue_IsKnown_AndOnlyAnUpdateRecordsWhereItIsNow(double? goal, string status)
    {
        const string before = """{ "version": 2, "results": { "t": { "A.cs": [{ "line": 1, "column": 1, "length": 1, "message": "CS1: x", "hash": "0" }] } } }""";
        Write(".betterer.results", before);
        var test = new BettererTest("t", _ => [new("x") { File = "A.cs", Line = 30, Column = 5, Rule = "CS1" }]) { Goal = goal };

        Assert.Equal(status, (await RunAsync(test)).Status.ToString());
        Assert.Equal(before, await File.ReadAllTextAsync(ResultsPath));

        Assert.Equal(status, (await RunAsync(test, update: true)).Status.ToString());
        Assert.Equal("A.cs:30:5 CS1: x", Assert.Single(((BettererIssues)Recorded("t")!).All).ToString());
    }

    [Fact]
    public async Task SlowTest_DoesNotUndoWhatAFasterRunRecordedInTheMeantime()
    {
        await RunAsync(new("t", _ => 10));

        var slow = await RunAsync(new("t", async _ =>
        {
            await RunAsync(new("t", _ => 7));
            return new BettererNumber(9);
        }));

        Assert.Equal("got worse: 9 instead of 7", slow.Reason);
        Assert.Equal("t: 7", AllRecorded);
    }

    [Fact]
    public async Task ErrorInATest_FailsIt_AndTheOthersStillRun()
    {
        Write(".betterer.results", """{ "version": "3", "results": { "throws": 3 } }""");
        var error = new InvalidOperationException("boom");

        var runs = await BettererRunner.RunAsync(
            [
                new("throws", double (_) => throw error),
                new("throws later", async Task<double> (_) =>
                {
                    await Task.Yield();
                    throw error;
                }),
                new("0 of 0", _ => 0.0 / 0),
                new("1 of 0", _ => 1.0 / 0),
                new("fine", _ => 7),
            ],
            ResultsPath,
            Options);

        Assert.Equal(
            [
                "failed: boom",
                "failed: boom",
                "failed: NaN cannot be compared with other numbers.",
                "failed: Infinity cannot be compared with other numbers.",
                null,
            ],
            runs.Select(run => run.Reason));
        Assert.Same(error, runs[0].Error);
        Assert.Equal("fine: 7, throws: 3", AllRecorded);
    }

    [Fact]
    public async Task ImpossiblePath_FailsTheTestThatReportsIt_AndTheOthersStillRun()
    {
        var runs = await BettererRunner.RunAsync([new("t", _ => [new("x") { File = "A\0.cs" }]), new("fine", _ => 7)], ResultsPath, Options);

        Assert.Equal([BettererRunStatus.Failed, BettererRunStatus.New], runs.Select(run => run.Status));
        Assert.Equal("fine: 7", AllRecorded);
    }

    [Fact]
    public async Task DuplicateNames_AreRejected_BeforeAnythingIsMeasured()
    {
        var measured = 0;
        BettererTest Test(string name) => new(name, _ => ++measured);

        var error = await Assert.ThrowsAsync<ArgumentException>(
            () => BettererRunner.RunAsync([Test("dup"), Test("other"), Test("dup")], ResultsPath, Options));

        Assert.Equal("Test names must be unique, but 'dup' is used more than once.", error.Message);
        Assert.False(File.Exists(ResultsPath));

        // These are two names. The numbers show that nothing was measured before.
        await BettererRunner.RunAsync([Test("case"), Test("Case")], ResultsPath, Options);
        Assert.Equal("Case: 2, case: 1", AllRecorded);
    }

    // The deadline would never come into effect.
    [Fact]
    public async Task DeadlineWithoutAGoal_IsRejected_BeforeAnythingIsMeasured()
    {
        var measured = 0;

        var error = await Assert.ThrowsAsync<ArgumentException>(() => BettererRunner.RunAsync(
            [new("fine", _ => ++measured), new("aimless", _ => ++measured) { Deadline = DateOnly.MaxValue }], ResultsPath, Options));

        Assert.Equal("'aimless' has a deadline, but no goal to meet by then.", error.Message);
        Assert.Equal(0, measured);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Name_IsRequired(string? name) => Assert.ThrowsAny<ArgumentException>(() => new BettererTest(name!, _ => 0));

    [Fact]
    public async Task Finished_IsCalledAfterEachTest_WhenItsResultIsRecorded()
    {
        var log = new List<string>();
        BettererTest Test(string name) => new(name, _ =>
        {
            log.Add($"measure {name}");
            return 1;
        });

        await BettererRunner.RunAsync(
            [Test("b"), Test("skipped") with { IsSkipped = true }, Test("a")],
            ResultsPath,
            Options with { Finished = run => log.Add($"{run.Test.Name} is {run.Status}, recorded: {AllRecorded}") });

        Assert.Equal(["measure b", "b is New, recorded: b: 1", "skipped is Skipped, recorded: b: 1", "measure a", "a is New, recorded: a: 1, b: 1"], log);
    }

    [Fact]
    public async Task SharedWork_IsDoneOnceInEachRun_AlsoIfItFails()
    {
        var log = new List<string>();
        BettererTest Test(string name, string work) => new(name, async context => new BettererNumber(await context.ShareAsync(work, () => DoAsync(work))));
        BettererTest[] tests = [Test("a", "build"), Test("b", "build"), Test("c", "broken build"), Test("d", "broken build")];

        await BettererRunner.RunAsync(tests, ResultsPath, Options);
        var runs = await BettererRunner.RunAsync(tests, ResultsPath, Options);

        Assert.Equal(["build", "broken build", "build", "broken build"], log);
        Assert.Equal([null, null, "failed: CS1002", "failed: CS1002"], runs.Select(run => run.Reason));

        async Task<double> DoAsync(string work)
        {
            log.Add(work);
            await Task.Yield();
            return work == "build" ? 1 : throw new InvalidOperationException("CS1002");
        }
    }

    // The name can be null, such as the namespace of a type that has none. No kind of lambda gets a warning for that.
    [Fact]
    public async Task Names_AreIssuesWithoutAFile_AndCountOnce()
    {
        string? none = null;
        BettererTest[] tests =
        [
            new("a", _ => ["App.Price", "App.Order", none, "", "App.Price"]),
            new("b", async _ => await Task.FromResult(new[] { "App.Price", "App.Order", none, "", "App.Price" })),
            new("c", IEnumerable<string> (_) => ["App.Price", "App.Order", "", "App.Price"]),
        ];

        foreach (var test in tests)
        {
            Assert.Equal([new("(blank)"), new("App.Order"), new("App.Price")], await FindAsync(test));
        }
    }

    [Fact]
    public async Task Function_CanBeAsynchronous()
    {
        await RunAsync(new("number", async _ => await Task.FromResult(3)));
        await RunAsync(new("names", async _ => await Task.FromResult(new[] { "App.Order", "App.Order" })));
        await RunAsync(new("issues", async _ => await Task.FromResult(new List<BettererIssue> { new("x"), new("x") })));

        Assert.Equal("issues: 2 issue(s), names: 1 issue(s), number: 3", AllRecorded);
    }

    // A full path is another one on every machine. What only looks like one, such as the route of a web application, stays.
    [Fact]
    public async Task NamesOfFiles_StartInTheBaseDirectory()
    {
        Write("src/A.cs");
        var (route, folder) = (PathOf("orders"), PathOf("src"));

        var issues = await FindAsync(new("t", context => [.. context.FindFiles(["src/*.cs"]), "src/A.cs", route, folder, "src/B.cs"]));

        Assert.Equal([new(route), new(folder), new("src/A.cs"), new("src/B.cs")], issues);
    }

    [Fact]
    public async Task Files_AreRecordedFromTheBaseDirectory()
    {
        BettererIssue In(string file) => new("x") { File = file };

        await RunAsync(new("t", _ => [In(PathOf("App/Order.cs")), In("App/Order.cs"), In("App\\Order.cs"), In(PathOf("../Lib/Price.cs"))]));

        Assert.Equal(["../Lib/Price.cs", "App/Order.cs", "App/Order.cs", "App/Order.cs"], ((BettererIssues)Recorded("t")!).All.Select(issue => issue.File));
    }

    // In a.B.C, both a and a.B can be null.
    [Fact]
    public async Task EqualIssuesAtTheSamePlace_CountEach()
    {
        BettererTest Test(int count) => new("t", _ => Enumerable.Repeat(new BettererIssue("x") { File = "A.cs", Line = 1, Column = 1 }, count));

        await RunAsync(Test(2));

        Assert.Equal(BettererRunStatus.Same, (await RunAsync(Test(2))).Status);
        Assert.Equal("got worse: 1 new issue(s)", (await RunAsync(Test(3))).Reason);
        Assert.Equal(BettererRunStatus.Better, (await RunAsync(Test(1))).Status);
    }
}
