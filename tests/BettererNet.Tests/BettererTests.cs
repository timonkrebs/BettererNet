using System.Text.Json;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    private string ResultsPath => Path.Combine(_dir, BettererResultsFile.DefaultFileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private Betterer NewBetterer(string testName = "Test") => new(testName, ResultsPath);

    private static BettererResult Result(params string[] issues)
    {
        var result = new BettererResult();
        result.FailingTypeNames.AddRange(issues);
        return result;
    }

    private async Task<List<string>?> ReadBaseline(string testName = "Test")
    {
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        return file.TryGet(testName, out var value) ? value!.Deserialize<List<string>>() : null;
    }

    [Fact]
    public async Task FirstFailure_WithoutAllow_ThrowsAndWritesNoBaseline()
    {
        await Assert.ThrowsAsync<BettererAssertionException>(
            () => NewBetterer().AssertAsync(Result("Issue1")));

        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task FirstFailure_WithAllow_RecordsBaseline()
    {
        await NewBetterer().AssertAsync(Result("Issue1"), allowFirstFailure: true);

        Assert.Equal(new[] { "Issue1" }, await ReadBaseline());
    }

    [Fact]
    public async Task NoNewIssues_Passes()
    {
        await NewBetterer().AssertAsync(Result("Issue1"), allowFirstFailure: true);

        // Reporting the same issue again is not a regression.
        await NewBetterer().AssertAsync(Result("Issue1"));
    }

    [Fact]
    public async Task NewIssue_Throws()
    {
        await NewBetterer().AssertAsync(Result("Issue1"), allowFirstFailure: true);

        await Assert.ThrowsAsync<BettererAssertionException>(
            () => NewBetterer().AssertAsync(Result("Issue1", "Issue2")));
    }

    [Fact]
    public async Task Regression_DoesNotModifyBaseline()
    {
        await NewBetterer().AssertAsync(Result("Issue1"), allowFirstFailure: true);

        await Assert.ThrowsAsync<BettererAssertionException>(
            () => NewBetterer().AssertAsync(Result("Issue1", "Issue2")));

        // The accepted baseline must not be overwritten by the worse result.
        Assert.Equal(new[] { "Issue1" }, await ReadBaseline());
    }

    [Fact]
    public async Task FewerIssues_RatchetsBaselineDown()
    {
        await NewBetterer().AssertAsync(Result("Issue1", "Issue2"), allowFirstFailure: true);
        await NewBetterer().AssertAsync(Result("Issue1"));

        Assert.Equal(new[] { "Issue1" }, await ReadBaseline());
    }

    [Fact]
    public async Task ReorderedIssues_AreNotARegression_AndDoNotRewriteFile()
    {
        await NewBetterer().AssertAsync(Result("A", "B", "C"), allowFirstFailure: true);
        var before = await File.ReadAllTextAsync(ResultsPath);

        // Same set, different order: passes and leaves the results file byte-for-byte unchanged.
        await NewBetterer().AssertAsync(Result("C", "A", "B"));
        var after = await File.ReadAllTextAsync(ResultsPath);

        Assert.Equal(before, after);
    }

    [Fact]
    public async Task DifferentTestNames_AreIsolated()
    {
        await NewBetterer("TestA").AssertAsync(Result("A1"), allowFirstFailure: true);
        await NewBetterer("TestB").AssertAsync(Result("B1"), allowFirstFailure: true);

        // A regression in TestB must not disturb TestA's accepted baseline.
        await Assert.ThrowsAsync<BettererAssertionException>(
            () => NewBetterer("TestB").AssertAsync(Result("B1", "B2")));

        Assert.Equal(new[] { "A1" }, await ReadBaseline("TestA"));
        Assert.Equal(new[] { "B1" }, await ReadBaseline("TestB"));
    }

    [Fact]
    public async Task Success_RecordsAnEmptyBaseline_SoTheNextIssueFails()
    {
        await NewBetterer().AssertAsync(Result("Issue1"), allowFirstFailure: true);

        await NewBetterer().AssertAsync(Result(), allowFirstFailure: true);
        Assert.Empty((await ReadBaseline())!);

        // Without a recorded baseline this would look like a first failure, which is allowed here.
        await Assert.ThrowsAsync<BettererAssertionException>(
            () => NewBetterer().AssertAsync(Result("Issue2"), allowFirstFailure: true));
    }

    [Fact]
    public async Task FirstSuccess_NeedsNoOptIn()
    {
        await NewBetterer().AssertAsync(Result());

        Assert.Empty((await ReadBaseline())!);
    }

    [Fact]
    public async Task DefaultTestName_IsTheFileAndTheMethod()
    {
        await new Betterer(resultsPath: ResultsPath).AssertAsync(Result("Issue1"), allowFirstFailure: true);

        // The method alone would collide with a method of the same name in another class.
        Assert.Equal(new[] { "Issue1" }, await ReadBaseline("BettererTests.DefaultTestName_IsTheFileAndTheMethod"));
    }

    [Fact]
    public async Task GenericOverload_CountTest_RegressionThrows()
    {
        await new Betterer("Count", ResultsPath).AssertAsync(BettererCountTest.Create("Count", () => 2), allowFirstFailure: true);

        await Assert.ThrowsAsync<BettererAssertionException>(
            () => new Betterer("Count", ResultsPath).AssertAsync(BettererCountTest.Create("Count", () => 5)));
    }

    [Fact]
    public async Task GenericOverload_CountTest_ImprovementIsRecorded()
    {
        await new Betterer("Count", ResultsPath).AssertAsync(BettererCountTest.Create("Count", () => 5), allowFirstFailure: true);
        await new Betterer("Count", ResultsPath).AssertAsync(BettererCountTest.Create("Count", () => 3));

        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(3, file.Results["Count"].GetValue<long>());
    }
}
