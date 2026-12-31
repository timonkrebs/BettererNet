using Xunit;

namespace BettererNet.Tests;

/// <summary>The class that test projects use, whatever their test framework is.</summary>
public sealed class BettererTests : TestInDirectory
{
    // The environment variables the assertion sees. This run itself may be on a CI system.
    private readonly Dictionary<string, string> _variables = [];

    private double? RecordedCount => ((BettererNumber?)Recorded("Count"))?.Value;

    private IEnumerable<string>? RecordedIssues(string test) => ((BettererIssues?)Recorded(test))?.All.Select(issue => issue.ToString());

    private static BettererTest Count(double count) => new("Count", _ => count);

    private static BettererTest Names(params string[] names) => new("Names", _ => names);

    private static BettererTest Todos(params int[] lines) =>
        new("Todos", _ => lines.Select(line => new BettererIssue("TODO") { File = $"src/{line}.cs", Line = line, Column = 5 }));

    // Most tests go through this line, because a name belongs to the line of code that uses it.
    private Task Check(BettererTest test, bool allowFirstFailure = false) =>
        new Betterer { BaseDirectory = Root, Variable = _variables.GetValueOrDefault }.AssertAsync(test, allowFirstFailure);

    private static async Task<string> Fails(Task check) => (await Assert.ThrowsAsync<BettererAssertionException>(() => check)).Message;

    [Fact]
    public async Task FirstRun_WithIssues_NeedsAnOptIn()
    {
        var message = await Fails(Check(Names("App.Order")));

        Assert.Equal("""
            'Names' has no recorded result yet, and its first one is 1 issue(s).
              + App.Order
            Accept it with allowFirstFailure: true, or with the environment variable BETTERER_UPDATE=1.
            """, message, ignoreLineEndingDifferences: true);
        Assert.False(File.Exists(ResultsPath));

        await Check(Names("App.Order"), allowFirstFailure: true);
        Assert.Equal(["App.Order"], RecordedIssues("Names"));
    }

    [Fact]
    public async Task FirstRun_WithoutIssues_NeedsNone_AndIsRecorded()
    {
        await Check(Names());
        await Check(Count(0));

        Assert.Equal([], RecordedIssues("Names"));
        Assert.Equal(0, RecordedCount);

        // Without a recorded result these would look like a first run, which is allowed here.
        await Fails(Check(Names("App.Order"), allowFirstFailure: true));
        await Fails(Check(Count(1), allowFirstFailure: true));
    }

    [Theory]
    [InlineData(3, 3, false, true)]
    [InlineData(4, 3, false, false)]
    [InlineData(80, 80, true, true)]
    [InlineData(0, 80, true, false)] // 0 is only clean if a smaller number is better
    public async Task FirstRun_ThatMeetsTheGoal_NeedsNone(double count, double goal, bool biggerIsBetter, bool passes)
    {
        var error = await Record.ExceptionAsync(() => Check(Count(count) with { Goal = goal, BiggerIsBetter = biggerIsBetter }));

        Assert.Equal(passes ? null : typeof(BettererAssertionException), error?.GetType());
        Assert.Equal(passes ? count : null, RecordedCount);
    }

    [Fact]
    public async Task SameIssues_Pass_AndLeaveTheFileAlone()
    {
        // Writing the file would change its format.
        const string Before = """{"version":2,"results":{"Names":["A","B","C"]}}""";
        Write(".betterer.results", Before);

        await Check(Names("C", "A", "B"));

        Assert.Equal(Before, await File.ReadAllTextAsync(ResultsPath));
    }

    [Fact]
    public async Task Regression_NamesWhatIsNew_AndKeepsTheBaseline()
    {
        await Check(Names("App.Order"), allowFirstFailure: true);
        await Check(Count(2), allowFirstFailure: true);
        await Check(Todos(1), allowFirstFailure: true);
        var before = await File.ReadAllTextAsync(ResultsPath);
        _variables["BETTERER_UPDATE"] = "0"; // as good as none

        var names = await Fails(Check(Names("App.Order", "App.Price")));
        var count = await Fails(Check(Count(5)));
        var todos = await Fails(Check(Todos(1, 7)));

        Assert.Equal("""
            'Names' got worse: 1 new issue(s).
              + App.Price
            Fix the regression, or accept it with the environment variable BETTERER_UPDATE=1.
            """, names, ignoreLineEndingDifferences: true);
        Assert.StartsWith("'Count' got worse: 5 instead of 2.", count);
        Assert.Contains("  + src/7.cs:7:5 TODO", todos);
        Assert.DoesNotContain("src/1.cs", todos);
        Assert.Equal(before, await File.ReadAllTextAsync(ResultsPath));
    }

    [Fact]
    public async Task ManyNewIssues_AreCutOff()
    {
        var message = await Fails(Check(Names([.. Enumerable.Range(0, 13).Select(number => $"App.Type{number:00}")])));

        Assert.Contains("  + App.Type09", message);
        Assert.DoesNotContain("App.Type10", message);
        Assert.Contains("  ... and 3 more", message);
    }

    [Fact]
    public async Task Improvement_IsRecorded()
    {
        await Check(Names("App.Order", "App.Price"), allowFirstFailure: true);
        await Check(Count(5), allowFirstFailure: true);
        await Check(Todos(1, 7), allowFirstFailure: true);
        _variables["CI"] = ""; // as good as none

        await Check(Names("App.Order"));
        await Check(Count(3));
        await Check(Todos(7));

        Assert.Equal(["App.Order"], RecordedIssues("Names"));
        Assert.Equal(3, RecordedCount);
        Assert.Equal(["src/7.cs:7:5 TODO"], RecordedIssues("Todos"));
    }

    [Theory]
    [InlineData("CI")]
    [InlineData("TF_BUILD")]
    [InlineData("TEAMCITY_VERSION")]
    [InlineData("JENKINS_URL")]
    public async Task OnCi_AnImprovementThatIsNotCommitted_Fails(string variable)
    {
        await Check(Count(5), allowFirstFailure: true);
        _variables[variable] = "1";

        await Check(Count(5));
        var message = await Fails(Check(Count(3)));

        // Passing would let the next branch add the two issues again.
        Assert.Equal("""
            'Count' is better than the 5 in the results file: 3.
            Run the tests on your machine and commit .betterer.results.
            """, message, ignoreLineEndingDifferences: true);
        Assert.Equal(5, RecordedCount);
    }

    [Fact]
    public async Task OnCi_ABetterNumberInAMessage_IsMentioned_BecauseTheCountIsTheSame()
    {
        await Check(Complexity(14), allowFirstFailure: true);
        _variables["CI"] = "1";

        var message = await Fails(Check(Complexity(12)));

        Assert.StartsWith(
            "'Complexity' is better than the 1 issue(s) in the results file: 1 issue(s), with better numbers in the messages.",
            message);

        static BettererTest Complexity(int number) =>
            new("Complexity", _ => [new BettererIssue($"from {number} to the 10 allowed.") { Rule = "S3776" }]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("False")]
    public async Task ACiVariableThatSaysNo_RecordsProgress(string value)
    {
        await Check(Count(5), allowFirstFailure: true);
        _variables["CI"] = value;

        await Check(Count(3));

        Assert.Equal(3, RecordedCount);
    }

    [Fact]
    public async Task OnCi_AFirstResultThatIsNotCommitted_Fails_EvenIfItIsAllowed()
    {
        _variables["CI"] = "1";

        var message = await Fails(Check(Count(5), allowFirstFailure: true));

        Assert.StartsWith("'Count' is not in the results file: 5.", message);
        Assert.False(File.Exists(ResultsPath));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("1", false)]
    [InlineData("true", false)]
    [InlineData("True", false)] // $env:BETTERER_UPDATE = $true in PowerShell
    public async Task UpdateRequested_AcceptsEverything_AlsoOnCi(string value, bool isCi)
    {
        await Check(Count(2), allowFirstFailure: true);
        _variables["BETTERER_UPDATE"] = value;
        _variables["CI"] = isCi ? "1" : "";

        await Check(Count(5));
        await Check(Names("App.Order"));

        Assert.Equal(5, RecordedCount);
        Assert.Equal(["App.Order"], RecordedIssues("Names"));
    }

    [Fact]
    public async Task Expired_KeepsTheProgress_AndNamesTheDeadline()
    {
        var expired = Count(3) with { Goal = 0, Deadline = new DateOnly(2020, 1, 2) };

        var first = await Fails(Check(expired));
        Assert.False(File.Exists(ResultsPath)); // that still needs an opt-in

        await Check(Count(5), allowFirstFailure: true);
        var second = await Fails(Check(expired));

        Assert.Equal(first, second);
        Assert.Equal("""
            'Count' did not meet its goal of 0 by 2020-01-02: 3.
            Meet the goal, or move the deadline.
            """, second, ignoreLineEndingDifferences: true);
        Assert.Equal(3, RecordedCount);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public async Task OverBudget_IsNeverRecorded(string update)
    {
        _variables["BETTERER_UPDATE"] = update;

        var message = await Fails(Check(Count(12) with { Budget = 10 }, allowFirstFailure: true));

        Assert.Equal("""
            'Count' is over budget: 12 instead of at most 10.
            Improve the result, or change the budget.
            """, message, ignoreLineEndingDifferences: true);
        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task ErrorInATest_IsThrownAsItIs()
    {
        var error = new FileNotFoundException("no report");

        Assert.Same(error, await Assert.ThrowsAsync<FileNotFoundException>(() => Check(new("Count", double (_) => throw error))));
        Assert.Contains(nameof(ErrorInATest_IsThrownAsItIs), error.StackTrace); // the line that failed
        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task ResultOfAnotherKind_FailsTheTest_UntilAnUpdateReplacesIt()
    {
        await Check(Count(5), allowFirstFailure: true);
        var other = new BettererTest("Count", _ => ["App.Order"]);

        var message = await Fails(Check(other));
        Assert.Equal(
            "'Count' does not fit its recorded result. If the test changed on purpose, replace the result with --update (BETTERER_UPDATE=1 in a test framework).",
            message);
        Assert.Equal(5, RecordedCount);

        _variables["BETTERER_UPDATE"] = "1";
        await Check(other);
        Assert.Equal(["App.Order"], RecordedIssues("Count"));
    }

    [Fact]
    public async Task DamagedResultsFile_IsKept_EvenIfAnUpdateIsRequested()
    {
        const string Conflict = "<<<<<<< ours";
        Write(".betterer.results", Conflict);
        _variables["BETTERER_UPDATE"] = "1";

        // Measuring can take long, so the file is read before.
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Check(new("Count", double (_) => throw new InvalidOperationException())));

        Assert.Contains("contains conflict markers", error.Message);
        Assert.Equal(Conflict, await File.ReadAllTextAsync(ResultsPath));
    }

    [Fact]
    public async Task SkippedTest_DoesNotRun()
    {
        await Check(new("Count", double (_) => throw new InvalidOperationException()) { IsSkipped = true });

        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task TwoTestsWithTheSameName_AreRejected()
    {
        await Check(Count(5), allowFirstFailure: true);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new Betterer { BaseDirectory = Root }.AssertAsync(Count(3)));

        Assert.StartsWith("Two tests are called 'Count': ", error.Message);
        Assert.Contains("BettererTests.cs:", error.Message);
        Assert.Equal(5, RecordedCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BaseDirectory_IsWhereFilesAndResultsAre(bool isFull)
    {
        Write("src/Order.cs", "// TODO");

        // A relative one starts at the test project, although the tests run in the build output.
        var directory = isFull ? Root : Path.GetRelativePath(BettererProjectDirectory.Find("", AppContext.BaseDirectory), Root);
        await new Betterer { BaseDirectory = directory, Variable = _ => null }.AssertAsync(
            BettererRegexTest.Create("Todos", "TODO", ["**/*.cs"]), allowFirstFailure: true);

        Assert.Equal(["src/Order.cs:1:4 TODO"], RecordedIssues("Todos"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResultsPath_IsFullOrStartsInTheBaseDirectory(bool isFull)
    {
        var path = PathOf("shared/debt.results");

        await new Betterer { BaseDirectory = PathOf("tests"), ResultsPath = isFull ? path : "../shared/debt.results", Variable = _ => null }
            .AssertAsync(Count(0));

        Assert.Equal(["Count"], BettererResultsFile.Read(path).Keys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AsyncTest_WorksWithoutASynchronizationContext_AndWithABlockedOne(bool isBlocked)
    {
        // Most test frameworks have none. That of a user interface is blocked while its only thread waits for the assertion.
        await Task.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(isBlocked ? new BlockedContext() : null);
            return Check(new("Count", async _ =>
            {
                await Task.Delay(1).ConfigureAwait(false);
                return new BettererNumber(0);
            }));
        }).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(0, RecordedCount);
    }

    [Fact]
    public async Task ParallelTests_AreMeasuredAtTheSameTime()
    {
        // Each test waits for the other one, so both only get past the barrier when they overlap.
        using var barrier = new Barrier(2);
        Task Run(string name) => Task.Run(() => Check(
            new(name, _ => barrier.SignalAndWait(TimeSpan.FromSeconds(30)) ? 1 : throw new TimeoutException()), allowFirstFailure: true));

        await Task.WhenAll(Run("A"), Run("B"));

        Assert.Equal(["A", "B"], BettererResultsFile.Read(ResultsPath).Keys);
    }

    [Fact]
    public async Task ParallelTests_DoNotLoseResults()
    {
        var names = Enumerable.Range(0, 25).Select(number => $"Test{number:00}").ToList();

        await Task.WhenAll(names.Select(name => Task.Run(() => Check(new(name, _ => [$"Issue of {name}"]), allowFirstFailure: true))));

        Assert.Equal(names, BettererResultsFile.Read(ResultsPath).Keys);
        Assert.All(names, name => Assert.Equal([$"Issue of {name}"], RecordedIssues(name)));
    }

    [Fact]
    public void Variables_AreThoseOfTheEnvironment() => Assert.Equal(Environment.GetEnvironmentVariable("PATH"), new Betterer().Variable("PATH"));

    [Fact]
    public void ProjectDirectory_IsTheDirectoryOfTheProjectFile() =>
        Assert.True(File.Exists(Path.Combine(BettererProjectDirectory.Find("", AppContext.BaseDirectory), "BettererNet.Tests.csproj")));

    // With the artifacts layout of the SDK, for example.
    [Fact]
    public void ProjectDirectory_IsFoundByTheSourceFile_IfTheOutputIsElsewhere()
    {
        Write("App.Tests/App.Tests.csproj");
        var source = Write("App.Tests/Orders/OrderTests.cs");
        var output = Path.GetDirectoryName(Write("artifacts/bin/App.Tests/debug/App.Tests.dll"))!;

        Assert.Equal(PathOf("App.Tests"), BettererProjectDirectory.Find(source, output));
        Assert.Equal(PathOf("App.Tests"), BettererProjectDirectory.Find("/_/App.Tests/Orders/OrderTests.cs", output)); // a CI build
    }

    private sealed class BlockedContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
        }
    }
}
