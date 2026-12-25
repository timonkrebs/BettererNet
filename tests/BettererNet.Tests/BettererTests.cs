using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace BettererNet.Tests;

/// <summary>The class that test projects use, whatever their test framework is.</summary>
public sealed class BettererTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    // The environment variables the assertion sees. This run itself may be on a CI system.
    private readonly List<string> _variables = [];

    private string ResultsPath => Path.Combine(_dir, BettererResultsFile.DefaultFileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private Betterer NewBetterer(string? testName = null) =>
        new(testName, ResultsPath) { Variable = name => _variables.Contains(name) ? "1" : null };

    // All tests go through these two lines, because a name belongs to the line of code that uses it.
    private Task Check(IBettererTest test, bool allowFirstFailure = false) => NewBetterer().AssertAsync(test, allowFirstFailure);

    private Task Check(string[] names, string testName = "Test", bool allowFirstFailure = false) =>
        NewBetterer(testName).AssertAsync(new BettererResult { FailingTypeNames = [.. names] }, allowFirstFailure);

    private Task Check(long count, bool allowFirstFailure = false) => Check(BettererCountTest.Create("Count", () => count), allowFirstFailure);

    private async Task<BettererAssertionException> Fails(Task check) => await Assert.ThrowsAsync<BettererAssertionException>(() => check);

    private async Task<JsonNode?> Baseline(string testName) =>
        (await BettererResultsFile.LoadAsync(ResultsPath)).TryGet(testName, out var value) ? value : null;

    private async Task<List<string>?> Names(string testName = "Test") => (await Baseline(testName))?.Deserialize<List<string>>();

    private async Task<long?> Count() => (await Baseline("Count"))?.GetValue<long>();

    [Fact]
    public async Task FirstRun_WithIssues_NeedsAnOptIn()
    {
        var failure = await Fails(Check(["App.Order"]));

        Assert.Contains("'Test' has no baseline yet", failure.Message);
        Assert.Contains("+ App.Order", failure.Message);
        Assert.Contains("allowFirstFailure: true", failure.Message);
        Assert.False(File.Exists(ResultsPath));

        await Check(["App.Order"], allowFirstFailure: true);
        Assert.Equal(["App.Order"], await Names());
    }

    [Fact]
    public async Task FirstRun_WithoutIssues_NeedsNone_AndIsRecorded()
    {
        await Check([]);
        await Check(0);

        Assert.Empty((await Names())!);
        Assert.Equal(0, await Count());

        // Without a recorded baseline these would look like a first run, which is allowed here.
        await Fails(Check(["App.Order"], allowFirstFailure: true));
        await Fails(Check(1, allowFirstFailure: true));
    }

    [Fact]
    public async Task SameIssues_Pass_AndLeaveTheFileAlone()
    {
        await Check(["A", "B", "C"], allowFirstFailure: true);
        var before = await File.ReadAllTextAsync(ResultsPath);

        await Check(["C", "A", "B"]);

        Assert.Equal(before, await File.ReadAllTextAsync(ResultsPath));
    }

    [Fact]
    public async Task Regression_NamesWhatIsNew_AndKeepsTheBaseline()
    {
        await Check(["App.Order"], allowFirstFailure: true);
        await Check(2, allowFirstFailure: true);
        BettererTest<BettererFileIssues> Todos(params int[] lines) => BettererFileTest.Create("Todos", () =>
            lines.Aggregate(new BettererFileIssues(), (issues, line) => issues.Add($"src/{line}.cs", line, 5, 4, "TODO")));
        await Check(Todos(1), allowFirstFailure: true);

        var names = await Fails(Check(["App.Order", "App.Price"]));
        var count = await Fails(Check(5));
        var files = await Fails(Check(Todos(1, 7)));

        Assert.StartsWith("'Test' got worse.", names.Message);
        Assert.Contains("+ App.Price", names.Message);
        Assert.DoesNotContain("+ App.Order", names.Message);
        Assert.StartsWith("'Count' got worse: 5 instead of 2.", count.Message);
        Assert.Contains("+ src/7.cs:7:5 TODO", files.Message);
        Assert.DoesNotContain("src/1.cs", files.Message);
        Assert.Contains("BETTERER_UPDATE=1", files.Message);
        Assert.Equal(["App.Order"], await Names());
        Assert.Equal(2, await Count());
    }

    [Fact]
    public async Task ManyNewIssues_AreCutOff()
    {
        var failure = await Fails(Check([.. Enumerable.Range(0, 13).Select(number => $"App.Type{number:00}")]));

        Assert.Contains("+ App.Type09", failure.Message);
        Assert.DoesNotContain("App.Type10", failure.Message);
        Assert.Contains("... and 3 more", failure.Message);
    }

    [Fact]
    public async Task Improvement_IsRecorded()
    {
        await Check(["App.Order", "App.Price"], allowFirstFailure: true);
        await Check(5, allowFirstFailure: true);

        await Check(["App.Order"]);
        await Check(3);

        Assert.Equal(["App.Order"], await Names());
        Assert.Equal(3, await Count());
    }

    [Theory]
    [InlineData("CI")]
    [InlineData("TF_BUILD")]
    [InlineData("TEAMCITY_VERSION")]
    [InlineData("JENKINS_URL")]
    public async Task OnCi_AnImprovementThatIsNotCommitted_Fails(string variable)
    {
        await Check(5, allowFirstFailure: true);
        _variables.Add(variable);

        await Check(5);
        var failure = await Fails(Check(3));

        // Passing would let the next branch add the two issues again.
        Assert.Equal("'Count' got better than the results file. Run the tests on your machine and commit .betterer.results.", failure.Message);
        Assert.Equal(5, await Count());
    }

    [Fact]
    public async Task OnCi_AFirstResultThatIsNotCommitted_Fails_EvenIfItIsAllowed()
    {
        _variables.Add("CI");

        var failure = await Fails(Check(5, allowFirstFailure: true));

        Assert.StartsWith("'Count' is not in the results file.", failure.Message);
        Assert.False(File.Exists(ResultsPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateRequested_AcceptsEverything_AlsoOnCi(bool isCi)
    {
        await Check(2, allowFirstFailure: true);
        _variables.AddRange(isCi ? ["BETTERER_UPDATE", "CI"] : ["BETTERER_UPDATE"]);

        await Check(5);
        await Check(["App.Order"]);

        Assert.Equal(5, await Count());
        Assert.Equal(["App.Order"], await Names());
    }

    [Fact]
    public async Task Expired_KeepsTheProgress_AndNamesTheDeadline()
    {
        BettererTest<long> Test(long count) => BettererCountTest.Create(
            "Count", () => count, goal: 0, deadline: new DateTimeOffset(2020, 1, 2, 0, 0, 0, TimeSpan.Zero));

        var first = await Fails(Check(Test(3)));
        Assert.False(File.Exists(ResultsPath)); // that still needs an opt-in

        await Check(5, allowFirstFailure: true);
        var second = await Fails(Check(Test(3)));

        Assert.Equal(first.Message, second.Message);
        Assert.StartsWith("'Count' did not meet its goal by its deadline of 2020-01-02.", second.Message);
        Assert.DoesNotContain("BETTERER_UPDATE", second.Message); // it would not help
        Assert.Equal(3, await Count());
    }

    [Fact]
    public async Task OverBudget_IsNeverRecorded()
    {
        var failure = await Fails(Check(BettererCountTest.Create("Count", () => 12).WithOwnership(budget: 10), allowFirstFailure: true));

        Assert.StartsWith("'Count' is over budget: 12 exceeds the budget of 10.", failure.Message);
        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task ErrorInATest_IsThrownAsItIs()
    {
        var error = await Assert.ThrowsAsync<FileNotFoundException>(
            () => Check(BettererCountTest.Create("Count", () => throw new FileNotFoundException("no report"))));

        Assert.Equal("no report", error.Message);
        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task SkippedTest_DoesNotRun()
    {
        await Check(new BettererTest<long>("Count", () => throw new InvalidOperationException(), BettererConstraints.Smaller, isSkipped: true));

        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task TwoTestsWithTheSameName_AreRejected()
    {
        await Check(5, allowFirstFailure: true);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => NewBetterer().AssertAsync(BettererCountTest.Create("Count", () => 3)));

        Assert.StartsWith("Two tests are called 'Count': ", error.Message);
        Assert.Contains("BettererTests.cs:", error.Message);
        Assert.Equal(5, await Count());
    }

    [Fact]
    public async Task DefaultTestName_IsTheFileAndTheMethod()
    {
        await new Betterer(resultsPath: ResultsPath) { Variable = _ => null }
            .AssertAsync(new BettererResult { FailingTypeNames = ["App.Order"] }, allowFirstFailure: true);

        // The method alone would collide with a method of the same name in another class.
        Assert.Equal(["App.Order"], await Names("BettererTests.DefaultTestName_IsTheFileAndTheMethod"));
    }

    [Fact]
    public async Task ParallelTests_AreMeasuredAtTheSameTime()
    {
        // Each test waits for the other one, so both only get past the barrier when they overlap.
        using var barrier = new Barrier(2);
        Task Run(string name) => Task.Run(() => Check(
            BettererCountTest.Create(name, () => barrier.SignalAndWait(TimeSpan.FromSeconds(30)) ? 1 : throw new TimeoutException()),
            allowFirstFailure: true));

        await Task.WhenAll(Run("A"), Run("B"));

        Assert.Equal(["A", "B"], (await BettererResultsFile.LoadAsync(ResultsPath)).Results.Keys);
    }

    [Fact]
    public async Task ParallelTests_DoNotLoseResults()
    {
        var names = Enumerable.Range(0, 25).Select(number => $"Test{number:00}").ToList();

        await Task.WhenAll(names.Select(name => Task.Run(() => Check([$"Issue of {name}"], name, allowFirstFailure: true))));

        Assert.Equal(names, (await BettererResultsFile.LoadAsync(ResultsPath)).Results.Keys);
        foreach (var name in names)
        {
            Assert.Equal([$"Issue of {name}"], await Names(name));
        }
    }

    [Fact]
    public void ProjectDirectory_IsTheDirectoryOfTheProjectFile() =>
        Assert.True(File.Exists(Path.Combine(BettererProjectDirectory.Find(), "BettererNet.Tests.csproj")));
}
