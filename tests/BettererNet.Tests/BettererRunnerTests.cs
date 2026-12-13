using System.Text.Json.Nodes;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRunnerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    private string ResultsPath => Path.Combine(_dir, BettererResultsFile.DefaultFileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task RecordsNewResults_AndReportsSuccess()
    {
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        var tests = new IBettererTest[]
        {
            BettererCountTest.Create("a", () => 3),
            BettererCountTest.Create("b", () => 0, goal: 0),
        };

        var summary = await BettererRunner.RunAsync(tests, file);

        Assert.False(summary.IsFailure);
        Assert.Equal(1, summary.CountOf(BettererRunStatus.New));
        Assert.Equal(1, summary.CountOf(BettererRunStatus.Complete));

        var reloaded = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.True(reloaded.TryGet("a", out var a));
        Assert.Equal(3, a!.GetValue<long>());
        Assert.True(reloaded.TryGet("b", out var b));
        Assert.Equal(0, b!.GetValue<long>());
    }

    [Fact]
    public async Task WorseResult_FailsSuite_AndDoesNotOverwriteBaseline()
    {
        var seed = await BettererResultsFile.LoadAsync(ResultsPath);
        seed.Set("a", JsonValue.Create(5L));
        await seed.SaveAsync();

        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        var summary = await BettererRunner.RunAsync(new IBettererTest[] { BettererCountTest.Create("a", () => 8) }, file);

        Assert.True(summary.IsFailure);
        Assert.Equal(1, summary.CountOf(BettererRunStatus.Worse));

        var reloaded = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(5, reloaded.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task ReadOnlyRun_ListsTheOutOfDateTests_AndLeavesTheFileAlone()
    {
        var seed = await BettererResultsFile.LoadAsync(ResultsPath);
        seed.Set("better", JsonValue.Create(5L));
        seed.Set("same", JsonValue.Create(3L));
        seed.Set("worse", JsonValue.Create(1L));
        seed.Set("done", JsonValue.Create(0L));
        await seed.SaveAsync();
        var before = await File.ReadAllTextAsync(ResultsPath);

        var tests = new IBettererTest[]
        {
            BettererCountTest.Create("new", () => 7),
            BettererCountTest.Create("better", () => 2),
            BettererCountTest.Create("same", () => 3),
            BettererCountTest.Create("worse", () => 9),
            BettererCountTest.Create("done", () => 0, goal: 0),
        };

        var summary = await BettererRunner.RunAsync(tests, await BettererResultsFile.LoadAsync(ResultsPath), write: false);

        // Only results a writing run would record count: the new one and the improved one. A
        // regression is never recorded, and the completed test already matches its baseline.
        Assert.Equal(new[] { "new", "better" }, summary.OutOfDateTests);
        Assert.True(summary.IsOutOfDate);
        Assert.Equal(BettererRunStatus.Complete, summary.Runs[4].Status);
        Assert.Equal(before, await File.ReadAllTextAsync(ResultsPath));
    }

    [Fact]
    public async Task WritingRun_RecordsItsResults_SoNothingIsOutOfDate()
    {
        var seed = await BettererResultsFile.LoadAsync(ResultsPath);
        seed.Set("better", JsonValue.Create(5L));
        await seed.SaveAsync();

        var tests = new IBettererTest[]
        {
            BettererCountTest.Create("new", () => 7),
            BettererCountTest.Create("better", () => 2),
        };

        var summary = await BettererRunner.RunAsync(tests, await BettererResultsFile.LoadAsync(ResultsPath));

        Assert.Empty(summary.OutOfDateTests);
        Assert.False(summary.IsOutOfDate);
        var reloaded = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(2, reloaded.Results["better"].GetValue<long>());
        Assert.Equal(7, reloaded.Results["new"].GetValue<long>());
    }

    [Fact]
    public async Task IsByteStable_AcrossRuns()
    {
        IBettererTest[] Tests() => new IBettererTest[]
        {
            BettererCountTest.Create("a", () => 3),
            BettererCountTest.Create("b", () => 7),
        };

        await BettererRunner.RunAsync(Tests(), await BettererResultsFile.LoadAsync(ResultsPath));
        var first = await File.ReadAllTextAsync(ResultsPath);

        await BettererRunner.RunAsync(Tests(), await BettererResultsFile.LoadAsync(ResultsPath));
        var second = await File.ReadAllTextAsync(ResultsPath);

        Assert.Equal(first, second);
    }
}
