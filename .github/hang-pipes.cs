#:property PublishAot=false
#:property TargetFramework=net10.0
// Some threads read what short processes write, which is nothing. Another one starts processes that live for 3 seconds.
// If one of those inherits a pipe of the others, reading takes as long as it lives. With `lock`, only one process starts at a time.
using System.Diagnostics;

var duration = TimeSpan.FromSeconds(double.Parse(args[0]));
var hasLock = args.Length > 1;
var oneAtATime = new Lock();
var time = Stopwatch.StartNew();
long reads = 0, late = 0, starts = 0, refused = 0;
var problem = "none";
var threads = Enumerable.Range(0, 3).Select(_ => new Thread(Read)).Append(new Thread(StartLongOnes)).ToList();
threads.ForEach(thread => thread.Start());
threads.ForEach(thread => thread.Join());
Console.WriteLine(
    $"{Environment.OSVersion}, .NET {Environment.Version}, {(hasLock ? "one at a time" : "no lock")}: {starts} long processes, {reads} reads, " +
    $"{late} of them took more than 1.5 s. {refused} starts failed, the last problem: {problem}");

Process? Start(ProcessStartInfo info)
{
    try
    {
        if (!hasLock)
        {
            return Process.Start(info);
        }

        lock (oneAtATime)
        {
            return Process.Start(info);
        }
    }
    catch (Exception error)
    {
        Interlocked.Increment(ref refused);
        problem = error.Message;
        Thread.Sleep(100);
        return null;
    }
}

void Read()
{
    while (time.Elapsed < duration)
    {
        var one = Stopwatch.StartNew();
        using var process = Start(new ProcessStartInfo("/usr/bin/true") { RedirectStandardOutput = true, RedirectStandardError = true });
        if (process is null)
        {
            continue;
        }

        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Interlocked.Increment(ref reads);
        if (one.Elapsed > TimeSpan.FromSeconds(1.5))
        {
            Interlocked.Increment(ref late);
        }
    }
}

void StartLongOnes()
{
    while (time.Elapsed < duration)
    {
        using (Start(new ProcessStartInfo("/bin/sleep", "3")))
        {
            Interlocked.Increment(ref starts);
        }

        Thread.Sleep(20);
    }
}
