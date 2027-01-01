#:property PublishAot=false
#:property TargetFramework=net10.0
// Several threads in several processes take turns with three files. Each of them checks that nobody else has the file.
using BettererNet;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

var (directory, seconds, children) = (args[0], double.Parse(args[1]), int.Parse(args[2]));
Directory.CreateDirectory(directory);
var others = Enumerable.Range(0, children).Select(_ => Process.Start(Environment.ProcessPath!, [directory, args[1], "0"])).ToList();
var time = Stopwatch.StartNew();
var turns = new long[4];
var threads = turns.Select((_, i) => new Thread(() =>
{
    var random = new Random(Environment.ProcessId * 10 + i);
    while (time.Elapsed < TimeSpan.FromSeconds(seconds))
    {
        var file = Path.Combine(directory, $"file{random.Next(3)}");
        BettererFileLock.Run(file, () =>
        {
            using (new FileStream(file + ".owner", FileMode.CreateNew)) { }
            File.Delete(file + ".owner");
            return turns[i]++;
        });
    }
}) { IsBackground = true }).ToList();
threads.ForEach(thread => thread.Start());
while (threads.Exists(thread => !thread.Join(0)))
{
    Thread.Sleep(1000);
    if (time.Elapsed > TimeSpan.FromSeconds(seconds + 60))
    {
        Console.WriteLine($"HANG in process {Environment.ProcessId} after {turns.Sum()} turns");
        return 1;
    }
}
others.ForEach(other => other.WaitForExit());
Console.WriteLine($".NET {Environment.Version}, process {Environment.ProcessId}: {turns.Sum()} turns, {others.Count(other => other.ExitCode != 0)} other processes failed");
return others.Exists(other => other.ExitCode != 0) ? 1 : 0;


namespace BettererNet
{

/// <summary>
/// Lets one thread at a time use a results file, in all processes of the user on a machine or in a container: `dotnet test`
/// runs the target frameworks of a project in parallel, and test projects can share a file.
/// </summary>
internal static class BettererFileLock
{
    // Test frameworks run tests in parallel, and without a home directory there is no mutex.
    private static readonly ConcurrentDictionary<string, Lock> InThisProcess = new(StringComparer.Ordinal);

    /// <summary>Run <paramref name="action"/> while nobody else uses the file.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="action">What to do. It must not wait for other work, because a mutex belongs to its thread.</param>
    public static T Run<T>(string path, Func<T> action)
    {
        lock (InThisProcess.GetOrAdd(path, _ => new()))
        {
            // .NET keeps such a mutex in the home directory, on macOS in the one for temporary files, and knows its owner by
            // the process ID. Machines and containers that share this directory use the same IDs, and then .NET crashes or
            // hangs. So each of them has a mutex of its own.
            var container = new FileInfo("/proc/self/ns/pid").LinkTarget; // only exists on Linux
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{Environment.MachineName} {container} {path}"));
            using var mutex = Enter($"BettererNet-{Convert.ToHexString(hash)[..32]}");
            try
            {
                return action();
            }
            finally
            {
                mutex?.ReleaseMutex();
            }
        }
    }

    private static Mutex? Enter(string name)
    {
        try
        {
            var mutex = new Mutex(name, new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
            try
            {
                mutex.WaitOne();
            }
            catch (AbandonedMutexException)
            {
                // Another process was stopped in between. The file is never half written, so this one can go on.
            }

            return mutex;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or TypeInitializationException)
        {
            // A container may not have a home directory. (.NET 11 throws a TypeInitializationException then, .NET 10 one of
            // the others.) Go on without the mutex: progress that two processes at the same time would lose shows as out of
            // date in the next run.
            return null;
        }
    }
}
}
