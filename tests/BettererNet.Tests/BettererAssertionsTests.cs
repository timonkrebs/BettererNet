using System.Text.Json.Nodes;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererAssertionsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    private string ResultsPath => Path.Combine(_dir, BettererResultsFile.DefaultFileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static IBettererTest Count(string name, long value) => BettererCountTest.Create(name, () => value);

    private static void Fail(string message) => throw new FailSentinel(message);

    private async Task Seed(string name, long value)
    {
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        file.Set(name, JsonValue.Create(value));
        await file.SaveAsync();
    }

    [Fact]
    public async Task New_WithoutAllow_Fails_AndWritesNothing()
    {
        await Assert.ThrowsAsync<FailSentinel>(() =>
            BettererAssertions.AssertAsync(ResultsPath, Count("a", 3), allowFirstFailure: false, Fail));

        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task New_WithAllow_RecordsBaseline()
    {
        await BettererAssertions.AssertAsync(ResultsPath, Count("a", 3), allowFirstFailure: true, Fail);

        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(3, file.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Worse_Fails_AndKeepsBaseline()
    {
        await Seed("a", 2);

        await Assert.ThrowsAsync<FailSentinel>(() =>
            BettererAssertions.AssertAsync(ResultsPath, Count("a", 5), allowFirstFailure: false, Fail));

        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(2, file.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Better_RatchetsDown_WithoutFailing()
    {
        await Seed("a", 5);

        await BettererAssertions.AssertAsync(ResultsPath, Count("a", 3), allowFirstFailure: false, Fail);

        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(3, file.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Expired_KeepsTheProgress_AndNamesTheDeadline()
    {
        await Seed("a", 5);
        var test = BettererCountTest.Create("a", () => 3, goal: 0, deadline: new DateTimeOffset(2020, 1, 2, 0, 0, 0, TimeSpan.Zero));

        var failure = await Assert.ThrowsAsync<FailSentinel>(() =>
            BettererAssertions.AssertAsync(ResultsPath, test, allowFirstFailure: false, Fail));

        Assert.Contains("deadline of 2020-01-02", failure.Message);
        Assert.DoesNotContain("BETTERER_UPDATE", failure.Message); // it would not help
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(3, file.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Expired_WithoutABaseline_StillNeedsAnOptIn()
    {
        var test = BettererCountTest.Create("a", () => 3, goal: 0, deadline: new DateTimeOffset(2020, 1, 2, 0, 0, 0, TimeSpan.Zero));

        await Assert.ThrowsAsync<FailSentinel>(() =>
            BettererAssertions.AssertAsync(ResultsPath, test, allowFirstFailure: false, Fail));

        Assert.False(File.Exists(ResultsPath));
    }

    [Theory]
    [InlineData("/src/Shop.Tests/OrderTests.cs")]
    [InlineData(@"C:\src\Shop.Tests\OrderTests.cs")]
    public void DefaultTestName_IsTheFileAndTheMember(string callerFilePath) =>
        Assert.Equal("OrderTests.NoNewIssues", BettererAssertions.DefaultTestName(callerFilePath, "NoNewIssues"));

    [Fact]
    public void FindProjectDirectory_IsTheDirectoryOfTheProjectFile() =>
        Assert.True(File.Exists(Path.Combine(BettererAssertions.FindProjectDirectory(), "BettererNet.Tests.csproj")));

    private sealed class FailSentinel(string message) : Exception(message);
}
