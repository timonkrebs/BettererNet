using System.Diagnostics;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererFileLockTests : TestInDirectory
{
    [Fact]
    public async Task OtherThread_WaitsUntilTheFileIsFree()
    {
        var isFinished = false;
        var other = BettererFileLock.Run(ResultsPath, () =>
        {
            var waiting = Task.Run(() => BettererFileLock.Run(ResultsPath, () => isFinished));
            Thread.Sleep(200); // time to overtake
            isFinished = true;
            return waiting;
        });

        Assert.True(await other);
    }

    [Fact]
    public async Task OtherProcess_WaitsUntilTheFileIsFree()
    {
        Write("a.txt", "TODO");
        Write("betterer.json", """{ "tests": { "TODOs": { "type": "regex", "pattern": "TODO", "includes": ["*.txt"] } } }""");

        using var tool = BettererFileLock.Run(ResultsPath, () =>
        {
            Write(".betterer.results", "damaged");
            var process = Process.Start(
                "dotnet", [Path.Combine(AppContext.BaseDirectory, "betterernet.dll"), "start", "--config", PathOf("betterer.json"), "--reporter", "silent"]);
            process.WaitForExit(1000); // time to read the damaged file, which ends the tool
            File.Delete(ResultsPath);
            return process;
        });

        await tool.WaitForExitAsync();
        Assert.Equal(0, tool.ExitCode);
        Assert.NotNull(Recorded("TODOs"));
    }

    [Fact]
    public void FailedAction_LetsTheNextOneGoOn()
    {
        var other = Task.CompletedTask;
        Assert.Throws<InvalidDataException>(() => BettererFileLock.Run<int>(ResultsPath, () =>
        {
            other = Task.Run(() => BettererFileLock.Run(ResultsPath, () => 1));
            Thread.Sleep(200); // until it waits
            throw new InvalidDataException();
        }));

        // This thread must not end before the other one goes on, because that would free the file as well.
        Assert.True(SpinWait.SpinUntil(() => other.IsCompleted, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void OtherFile_IsFree()
    {
        // Another thread has to try, because the one that has a file can take it again.
        var isFree = BettererFileLock.Run(
            ResultsPath, () => Task.Run(() => BettererFileLock.Run(PathOf("other"), () => 1)).Wait(TimeSpan.FromSeconds(30)));

        Assert.True(isFree);
    }
}
