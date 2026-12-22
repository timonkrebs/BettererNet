using System.Text.Json.Nodes;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererCacheTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    private string ResultsPath => Path.Combine(_dir, BettererResultsFile.DefaultFileName);

    private string CachePath => Path.Combine(_dir, BettererCache.DefaultFileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Fingerprint_IsStable_AndChangesWithContent()
    {
        var file = Path.Combine(_dir, "a.txt");
        File.WriteAllText(file, "one");

        var first = BettererFileFingerprint.Compute(new[] { file });
        Assert.Equal(first, BettererFileFingerprint.Compute(new[] { file }));

        File.WriteAllText(file, "two");
        Assert.NotEqual(first, BettererFileFingerprint.Compute(new[] { file }));
    }

    [Fact]
    public async Task Cache_RoundTrips()
    {
        var cache = await BettererCache.LoadAsync(CachePath);
        Assert.True(cache.Set("a", "fp1"));
        Assert.False(cache.Set("a", "fp1"));
        await cache.SaveAsync();

        var reloaded = await BettererCache.LoadAsync(CachePath);
        Assert.True(reloaded.TryGet("a", out var fingerprint));
        Assert.Equal("fp1", fingerprint);
    }

    [Fact]
    public async Task Runner_SkipsWhenFingerprintUnchanged_AndRerunsWhenChanged()
    {
        var runs = 0;
        BettererTest<long> Test(string fingerprint) =>
            new("a", () => { runs++; return 1L; }, BettererConstraints.Smaller, fingerprint: () => fingerprint);

        // First run: nothing cached -> runs, records baseline and fingerprint.
        await BettererRunner.RunAsync([Test("fp1")], await BettererResultsFile.LoadAsync(ResultsPath), cache: await BettererCache.LoadAsync(CachePath));
        Assert.Equal(1, runs);

        // Same fingerprint -> skipped.
        await BettererRunner.RunAsync([Test("fp1")], await BettererResultsFile.LoadAsync(ResultsPath), cache: await BettererCache.LoadAsync(CachePath));
        Assert.Equal(1, runs);

        // Changed fingerprint -> re-runs.
        await BettererRunner.RunAsync([Test("fp2")], await BettererResultsFile.LoadAsync(ResultsPath), cache: await BettererCache.LoadAsync(CachePath));
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task Runner_RerunsWhenTheBaselineChanged()
    {
        var runs = 0;
        BettererTest<long> Test() => new("a", () => { runs++; return 5L; }, BettererConstraints.Smaller, fingerprint: () => "fp1");
        async Task<BettererSuiteSummary> RunAsync() => await BettererRunner.RunAsync(
            [Test()], await BettererResultsFile.LoadAsync(ResultsPath), write: false, cache: await BettererCache.LoadAsync(CachePath));

        var results = BettererResultsFile.Create(ResultsPath);
        results.Set("a", System.Text.Json.Nodes.JsonValue.Create(5L));
        await results.SaveAsync();
        await RunAsync();
        await RunAsync();
        Assert.Equal(1, runs);

        // Somebody committed a tighter baseline: with unchanged inputs, the result is now a regression.
        results.Set("a", System.Text.Json.Nodes.JsonValue.Create(3L));
        await results.SaveAsync();

        Assert.True((await RunAsync()).IsFailure);
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task Runner_NeitherCachesNorAnswersForASkippedTest()
    {
        BettererTest<long> Test(bool isSkipped) =>
            new("a", () => 5L, BettererConstraints.Smaller, isSkipped: isSkipped, fingerprint: () => "fp1");
        async Task<BettererRunSummary> RunAsync(bool isSkipped) => (await BettererRunner.RunAsync(
            [Test(isSkipped)], await BettererResultsFile.LoadAsync(ResultsPath), cache: await BettererCache.LoadAsync(CachePath))).Runs[0];

        Assert.Equal(BettererRunStatus.Skipped, (await RunAsync(isSkipped: true)).Status);
        Assert.False(File.Exists(CachePath));

        await RunAsync(isSkipped: false);
        Assert.Equal(BettererRunStatus.Skipped, (await RunAsync(isSkipped: true)).Status);
    }

    [Fact]
    public async Task Cache_OfAnotherDefinition_IsIgnored()
    {
        var cache = await BettererCache.LoadAsync(CachePath, "pattern: TODO");
        cache.Set("a", "fp1");
        await cache.SaveAsync();

        Assert.True((await BettererCache.LoadAsync(CachePath, "pattern: TODO")).TryGet("a", out _));
        Assert.False((await BettererCache.LoadAsync(CachePath, "pattern: FIXME")).TryGet("a", out _));
        Assert.False((await BettererCache.LoadAsync(CachePath)).TryGet("a", out _));
    }

    [Theory]
    [InlineData("1")] // written by 0.2.0-alpha
    [InlineData("\"0.0.1\"")]
    public async Task Cache_OfAnotherVersion_IsIgnored(string version)
    {
        // Another version can find other issues in the same files.
        var cache = await BettererCache.LoadAsync(CachePath);
        cache.Set("a", "fp");
        await cache.SaveAsync();
        var root = JsonNode.Parse(await File.ReadAllTextAsync(CachePath))!;
        root["version"] = JsonNode.Parse(version);
        await File.WriteAllTextAsync(CachePath, root.ToJsonString());

        Assert.False((await BettererCache.LoadAsync(CachePath)).TryGet("a", out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"fingerprints\": ")]
    [InlineData("{ \"fingerprints\": { \"a\": 1 } }")]
    public async Task DamagedCache_IsIgnored(string content)
    {
        await File.WriteAllTextAsync(CachePath, content);

        var cache = await BettererCache.LoadAsync(CachePath);

        Assert.False(cache.TryGet("a", out _));
    }

    [Fact]
    public async Task ReadOnlyRun_DoesNotCacheAResultItDidNotRecord()
    {
        var seed = await BettererResultsFile.LoadAsync(ResultsPath);
        seed.Set("a", System.Text.Json.Nodes.JsonValue.Create(5L));
        await seed.SaveAsync();

        var runs = 0;
        BettererTest<long> Test() =>
            new("a", () => { runs++; return 3L; }, BettererConstraints.Smaller, fingerprint: () => "fp1");

        async Task<BettererSuiteSummary> RunAsync(bool write) => await BettererRunner.RunAsync(
            [Test()], await BettererResultsFile.LoadAsync(ResultsPath), write: write, cache: await BettererCache.LoadAsync(CachePath));

        // The result improved (5 -> 3), but a read-only run does not record it...
        var first = await RunAsync(write: false);
        Assert.Equal(new[] { "a" }, first.OutOfDateTests);

        // ...so the next run with the same inputs has to run the test again and still say so. Trusting
        // the cache here would report the stale baseline as unchanged and let CI pass.
        var second = await RunAsync(write: false);
        Assert.Equal(2, runs);
        Assert.Equal(new[] { "a" }, second.OutOfDateTests);

        // Once a writing run has recorded the result, the cache may skip the test.
        await RunAsync(write: true);
        Assert.Equal(3, runs);
        var afterRecording = await RunAsync(write: false);
        Assert.Equal(3, runs);
        Assert.False(afterRecording.IsOutOfDate);
    }
}
