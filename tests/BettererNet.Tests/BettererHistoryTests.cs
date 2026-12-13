using Xunit;

namespace BettererNet.Tests;

public sealed class BettererHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    private string HistoryPath => Path.Combine(_dir, "history.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task AppendSaveLoad_RoundTrips()
    {
        var history = await BettererHistory.LoadAsync(HistoryPath);
        history.Append(new BettererHistorySnapshot
        {
            Timestamp = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Counts = new Dictionary<string, long> { ["a"] = 5 },
        });
        history.Append(new BettererHistorySnapshot
        {
            Timestamp = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero),
            Counts = new Dictionary<string, long> { ["a"] = 3 },
        });
        await history.SaveAsync();

        var reloaded = await BettererHistory.LoadAsync(HistoryPath);

        Assert.Equal(2, reloaded.Snapshots.Count);
        Assert.Equal(3, reloaded.Snapshots[1].Counts["a"]);
    }

    [Fact]
    public void SynchronousLoadAndSave_RoundTrip()
    {
        var timestamp = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var history = BettererHistory.Load(HistoryPath);
        Assert.Empty(history.Snapshots);

        history.Append(new BettererHistorySnapshot
        {
            Timestamp = timestamp,
            Counts = new Dictionary<string, long> { ["a"] = 5 },
        });
        history.Save();

        var snapshot = Assert.Single(BettererHistory.Load(HistoryPath).Snapshots);
        Assert.Equal(timestamp, snapshot.Timestamp);
        Assert.Equal(5, snapshot.Counts["a"]);
        Assert.False(File.Exists(HistoryPath + ".tmp"));
    }

    [Fact]
    public async Task SynchronousAndAsynchronousIo_ShareOneFormat()
    {
        var history = BettererHistory.Load(HistoryPath);
        history.Append(new BettererHistorySnapshot
        {
            Timestamp = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Counts = new Dictionary<string, long> { ["b"] = 2, ["a"] = 5 },
        });
        history.Save();
        var writtenSynchronously = await File.ReadAllTextAsync(HistoryPath);

        // Reading with the async API and saving again must reproduce the file byte for byte.
        var reloaded = await BettererHistory.LoadAsync(HistoryPath);
        Assert.Equal(5, Assert.Single(reloaded.Snapshots).Counts["a"]);
        await reloaded.SaveAsync();

        Assert.Equal(writtenSynchronously, await File.ReadAllTextAsync(HistoryPath));
    }

    [Fact]
    public async Task RenderMarkdown_ShowsTrend()
    {
        var history = await BettererHistory.LoadAsync(HistoryPath);
        history.Append(new BettererHistorySnapshot
        {
            Timestamp = DateTimeOffset.UtcNow,
            Counts = new Dictionary<string, long> { ["TestA"] = 5 },
        });

        var markdown = history.RenderMarkdown();

        Assert.Contains("Betterer trend", markdown);
        Assert.Contains("TestA", markdown);
        Assert.Contains("5", markdown);
    }
}
