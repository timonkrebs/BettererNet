#:property PublishAot=false
// Some threads read what short processes write, which is nothing. Another one starts processes that live for 3 seconds.
// If one of those inherits a pipe of the others, reading takes as long as it lives.
using System.Diagnostics;

var duration = TimeSpan.FromSeconds(double.Parse(args[0]));
var time = Stopwatch.StartNew();
long reads = 0, late = 0, starts = 0;
var threads = Enumerable.Range(0, 3).Select(_ => new Thread(Read)).Append(new Thread(Start)).ToList();
threads.ForEach(thread => thread.Start());
threads.ForEach(thread => thread.Join());
Console.WriteLine($"{Environment.OSVersion}, .NET {Environment.Version}: {starts} long processes, {reads} reads, {late} of them took more than 1.5 s");

void Read()
{
    while (time.Elapsed < duration)
    {
        var one = Stopwatch.StartNew();
        using var process = Process.Start(new ProcessStartInfo("/usr/bin/true") { RedirectStandardOutput = true, RedirectStandardError = true })!;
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

void Start()
{
    while (time.Elapsed < duration)
    {
        Process.Start("/bin/sleep", "3");
        Interlocked.Increment(ref starts);
        Thread.Sleep(5);
    }
}
