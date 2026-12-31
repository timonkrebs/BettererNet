namespace BettererNet.Tests;

/// <summary>A test class with a directory of its own, which is deleted after each test.</summary>
public abstract class TestInDirectory : IDisposable
{
    // In a git hook, these name the repository of the hook. The tests would change that one instead of their own.
    static TestInDirectory() => Array.ForEach(["GIT_DIR", "GIT_INDEX_FILE"], name => Environment.SetEnvironmentVariable(name, null));

    protected string Root { get; } = WithoutLinks(Directory.CreateTempSubdirectory("betterernet").FullName);

    protected string ResultsPath => PathOf(".betterer.results");

    public void Dispose()
    {
        // Git marks its files as read-only, and Windows does not delete such files.
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(Root, recursive: true);
        GC.SuppressFinalize(this);
    }

    protected string PathOf(string name) => Path.GetFullPath(name, Root);

    /// <summary>Write a file, and the folders it is in. Returns its full path.</summary>
    protected string Write(string name, string content = "")
    {
        var path = PathOf(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>What is recorded for a test, or <c>null</c>.</summary>
    private protected BettererResult? Recorded(string test) => BettererResultsFile.Read(ResultsPath).GetValueOrDefault(test);

    /// <summary>Run a test, record its result as the command <c>start</c> does, and return how it ended.</summary>
    private protected async Task<BettererRunSummary> RunAsync(BettererTest test, bool update = false, bool isReadOnly = false)
    {
        var options = new BettererRunOptions { BaseDirectory = Root, AcceptsNew = true, Update = update, IsReadOnly = isReadOnly };
        return (await BettererRunner.RunAsync([test], ResultsPath, options))[0];
    }

    /// <summary>The issues that a test finds.</summary>
    protected async Task<IReadOnlyList<BettererIssue>> FindAsync(BettererTest test)
    {
        var run = await RunAsync(test, isReadOnly: true);
        return run.Error is null ? ((BettererIssues)run.Result!).All : throw run.Error;
    }

    // On macOS, the directory for temporary files is behind a link. People start the tool in a directory, and then a process
    // sees the real path of that. A build names its files by the real path, too.
    private static string WithoutLinks(string path)
    {
        if (Path.GetDirectoryName(path) is not { } parent)
        {
            return path;
        }

        var directory = new DirectoryInfo(Path.Combine(WithoutLinks(parent), Path.GetFileName(path)));
        return (directory.ResolveLinkTarget(returnFinalTarget: true) ?? directory).FullName;
    }
}
