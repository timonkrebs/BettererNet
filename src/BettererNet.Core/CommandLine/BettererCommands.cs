using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace BettererNet;

/// <summary>The commands of the command line. Each returns the exit code.</summary>
/// <param name="tests">The tests that a script defines.</param>
/// <param name="output">Where reports go.</param>
/// <param name="error">Where it says why nothing could be checked.</param>
/// <param name="currentDirectory">The directory in which the paths on the command line start.</param>
/// <param name="script">The full path of the script, or <c>null</c> for the tool.</param>
/// <param name="isLocalTool">Whether the tool comes from a tool manifest, so only <c>dotnet</c> finds it.</param>
internal sealed class BettererCommands(
    IEnumerable<BettererTest> tests,
    TextWriter output,
    TextWriter error,
    string currentDirectory,
    string? script = null,
    bool isLocalTool = false)
{
    private static string Version =>
        typeof(BettererCommands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    // Where the tool or the script looks for its configuration.
    private string Home => script is null ? currentDirectory : Path.GetDirectoryName(script)!;

    /// <param name="args">The command and its options.</param>
    /// <param name="stopWatching">Ends the command <c>watch</c>, which otherwise goes on until the program is stopped.</param>
    public Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken stopWatching = default) => ExplainErrorsAsync(async () =>
    {
        var line = BettererCommandLine.Parse(args);
        if (line.IsHelp || line.IsVersion)
        {
            await output.WriteLineAsync(line.IsHelp ? line.GetHelp(ProgramIn(currentDirectory, Quote)) : Version).ConfigureAwait(false);
            return 0;
        }

        return line.Command switch
        {
            "ci" => await CheckAsync(line, LoadSuite(line), isReadOnly: true).ConfigureAwait(false),
            "precommit" => await PrecommitAsync(line).ConfigureAwait(false),
            "watch" => await WatchAsync(line, stopWatching).ConfigureAwait(false),
            "results" => ShowResults(line),
            "merge" => Merge(line),
            "init" => Init(line),
            _ => await CheckAsync(line, LoadSuite(line)).ConfigureAwait(false),
        };
    });

    // The input is at fault, such as a wrong option or a damaged file. So a message says more than a stack trace.
    private async Task<int> ExplainErrorsAsync(Func<Task<int>> command)
    {
        try
        {
            return await command().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception
            is ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            await error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return 2;
        }
    }

    private async Task<int> CheckAsync(BettererCommandLine line, Suite suite, bool isReadOnly = false)
    {
        if (suite.Tests.Count == 0)
        {
            // Checking nothing must not look like success, for example in the wrong directory.
            throw new ArgumentException(suite.Config is null
                ? $"There is no betterer.json in {suite.BaseDirectory}. Name one with --config, or create one with `init`."
                : $"'{suite.Config}' defines no tests.");
        }

        var reporters = CreateReporters(line, suite.BaseDirectory);
        var runs = await BettererRunner.RunAsync(Filter(suite.Tests, test => test.Name, line.Filters), suite.ResultsPath, new BettererRunOptions
        {
            BaseDirectory = suite.BaseDirectory,
            Update = line.Update,
            AcceptsNew = true,
            IsReadOnly = isReadOnly,
            Finished = run => reporters.ForEach(reporter => reporter.ReportRun(run)),
        }).ConfigureAwait(false);

        var summary = new BettererSuiteSummary(runs, StartCommand(line))
        {
            // A filter is there to leave everything else alone.
            Orphans = line.Filters.Count > 0 ? [] : BettererRunner.FindOrphans(suite.Tests, suite.ResultsPath, remove: line.Update),
            RemovedOrphans = line.Update,
        };
        reporters.ForEach(reporter => reporter.ReportSuite(summary));
        return summary.IsFailure ? 1 : 0;
    }

    private async Task<int> PrecommitAsync(BettererCommandLine line)
    {
        var suite = LoadSuite(line);
        var code = await CheckAsync(line, suite).ConfigureAwait(false);
        if (code == 0 && File.Exists(suite.ResultsPath))
        {
            // At the top, because in the hook of a linked worktree git takes the directory it runs in for the top.
            RunGit(TopOf(Path.GetDirectoryName(suite.ResultsPath)!), "add", "--", suite.ResultsPath);
        }

        return code;
    }

    private async Task<int> WatchAsync(BettererCommandLine line, CancellationToken stop)
    {
        var root = TopOf(FindConfig(line) is { } config ? Path.GetDirectoryName(config)! : Home);

        // What a run writes itself must not start the next one.
        string?[] reports = [GetFullPath(line.Sarif), GetFullPath(line.Markdown)];
        var written = reports;

        // However much changes, one more run is enough.
        var changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        using var watcher = new FileSystemWatcher(root) { IncludeSubdirectories = true };
        watcher.Changed += OnChange;
        watcher.Created += OnChange;
        watcher.Deleted += OnChange;
        watcher.Renamed += OnChange;
        string? problem = null; // too many changes at once, or more folders than this system can watch
        watcher.Error += (_, failure) =>
        {
            problem = failure.GetException().Message;
            changes.Writer.TryWrite(true);
        };
        watcher.EnableRaisingEvents = true;

        while (true)
        {
            await ExplainErrorsAsync(() =>
            {
                // The configuration may name another results file now.
                var suite = LoadSuite(line);
                written = [.. reports, suite.ResultsPath, $"{suite.ResultsPath}.tmp"];
                return CheckAsync(line, suite);
            }).ConfigureAwait(false);

            if (Interlocked.Exchange(ref problem, null) is { } message)
            {
                await error.WriteLineAsync(message).ConfigureAwait(false);
            }

            await output.WriteLineAsync("Waiting for changes. Ctrl+C stops.").ConfigureAwait(false);
            await changes.Reader.ReadAsync(stop).ConfigureAwait(false);
            await Task.Delay(300, stop).ConfigureAwait(false); // to save several files takes a moment
            changes.Reader.TryRead(out _);
        }

        void OnChange(object sender, FileSystemEventArgs change)
        {
            // On Windows, a folder counts as changed when something in it is.
            var isFolder = change.ChangeType == WatcherChangeTypes.Changed && Directory.Exists(change.FullPath);

            // A run can also create the folder of a file.
            var separator = Path.DirectorySeparatorChar;
            var isWritten = written.Any(file => $"{file}{separator}".StartsWith($"{change.FullPath}{separator}", StringComparison.OrdinalIgnoreCase));

            var path = Path.GetRelativePath(root, change.FullPath).Split('/', '\\');
            var isGenerated = path.Any(part => part is "bin" or "obj") || path[..^1].Any(folder => folder.StartsWith('.'));
            if (!isFolder && !isWritten && !isGenerated)
            {
                changes.Writer.TryWrite(true);
            }
        }
    }

    private int ShowResults(BettererCommandLine line)
    {
        var suite = LoadSuite(line);
        var results = Filter(BettererResultsFile.Read(suite.ResultsPath), result => result.Key, line.Filters);
        var testsByName = suite.Tests.ToLookup(test => test.Name, StringComparer.Ordinal);

        // Without a configuration, or with --results, the file can belong to other tests, such as those of a test project.
        var knowsTests = (suite.Config is not null || suite.Tests.Count > 0) && line.Results is null;
        output.WriteLine($"Results file: {suite.ResultsPath}");
        output.WriteLine($"Tracked tests: {results.Count}");
        foreach (var (name, result) in results)
        {
            var test = testsByName[name].FirstOrDefault();
            BettererResultsOverview.Write(output, name, result, test, isOrphan: knowsTests && test is null);
        }

        return 0;
    }

    private int Merge(BettererCommandLine line)
    {
        var files = line.Files.Select(file => Path.GetFullPath(file, currentDirectory)).ToList();
        if (files.Find(file => !File.Exists(file)) is { } missing)
        {
            // It would pass for a file without results, and the merge would remove the others.
            throw new FileNotFoundException($"'{missing}' does not exist.");
        }

        // Git also names the base, first of all.
        var results = files.ConvertAll(BettererResultsFile.Read);
        BettererResultsFile.Write(files[^2], BettererResultsMerge.Merge(results[^2], results[^1], results.Count == 3 ? results[0] : null));
        return 0;
    }

    private int Init(BettererCommandLine line)
    {
        if (line.Automerge)
        {
            return SetUpMerge(LoadSuite(line).ResultsPath);
        }

        var config = FindConfig(line) ?? Path.Combine(Home, "betterer.json");
        if (File.Exists(config))
        {
            output.WriteLine($"{config} already exists.");
        }
        else
        {
            File.WriteAllText(config, """
                {
                  "$schema": "https://raw.githubusercontent.com/timonkrebs/BettererNet/main/src/BettererNet.Cli/betterer.schema.json",
                  "tests": {
                    "No TODOs": { "type": "regex", "pattern": "TODO", "includes": ["**/*.cs"] }
                  }
                }

                """);
            output.WriteLine($"Created {config}.");
        }

        output.WriteLine($"Next: {StartCommand(line)}");
        return 0;
    }

    private int SetUpMerge(string results)
    {
        var directory = Path.GetDirectoryName(results)!;
        Directory.CreateDirectory(directory);
        var attributes = Path.Combine(directory, ".gitattributes");
        var entry = $"{Quote(Path.GetFileName(results))} merge=betterer";
        var existing = File.Exists(attributes) ? File.ReadAllText(attributes) : string.Empty;
        if (!existing.Split('\n').Any(attribute => attribute.Trim() == entry))
        {
            File.AppendAllText(attributes, $"{(existing.Length > 0 && !existing.EndsWith('\n') ? "\n" : string.Empty)}{entry}\n");
        }

        // Git runs this at the top of the repository. But dotnet finds a local tool only where its manifest is, and below.
        var top = TopOf(directory);
        var folder = isLocalTool ? GetRelativePath(top, currentDirectory) : ".";
        var (start, back) = folder == "."
            ? (string.Empty, string.Empty)
            : ($"cd -- {QuoteForGit(folder)} && ", QuoteForGit($"{GetRelativePath(currentDirectory, top)}/"));
        var driver = $"{start}{ProgramIn(top, QuoteForGit)} merge";
        RunGit(directory, "config", "merge.betterer.driver", $"{driver} {back}%O {back}%A {back}%B");
        output.WriteLine($"Git now merges with `{driver}`. Commit {attributes}. Everybody else has to run this once, too.");
        return 0;
    }

    private string? FindConfig(BettererCommandLine line) => line.Config is null
        ? new[] { "betterer.json", "betterer.jsonc" }.Select(name => Path.Combine(Home, name)).FirstOrDefault(File.Exists)
        : GetFullPath(line.Config);

    private Suite LoadSuite(BettererCommandLine line)
    {
        var config = FindConfig(line);
        var directory = config is null ? Home : Path.GetDirectoryName(config)!;
        var (configured, results) = config is null
            ? ([], Path.Combine(directory, BettererResultsFile.DefaultFileName))
            : BettererConfigFile.Load(config);
        return new Suite([.. configured, .. tests], config, directory, GetFullPath(line.Results) ?? results);
    }

    private List<IBettererReporter> CreateReporters(BettererCommandLine line, string baseDirectory)
    {
        List<IBettererReporter> reporters = line.Reporter switch
        {
            "github" => [new BettererGitHubActionsReporter(OpenLog(), baseDirectory, Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY"))],
            "azure" => [new BettererAzurePipelinesReporter(OpenLog(), baseDirectory, Environment.GetEnvironmentVariable("AGENT_TEMPDIRECTORY"))],
            "silent" => [],
            _ => [new BettererConsoleReporter(output)],
        };

        if (GetFullPath(line.Sarif) is { } sarif)
        {
            reporters.Add(new BettererSarifReporter(sarif, baseDirectory));
        }

        if (GetFullPath(line.Markdown) is { } markdown)
        {
            reporters.Add(new BettererMarkdownReporter(markdown));
        }

        return reporters;

        // CI systems read UTF-8, but on Windows Console.Out writes in the code page of the console.
        TextWriter OpenLog() => output == Console.Out ? new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true } : output;
    }

    // A filter that starts with ! leaves out what it matches.
    private static List<T> Filter<T>(IEnumerable<T> items, Func<T, string> nameOf, IReadOnlyList<string> filters)
    {
        var wanted = filters.Where(filter => !filter.StartsWith('!')).Select(filter => new Regex(filter, RegexOptions.CultureInvariant)).ToList();
        var unwanted = filters.Where(filter => filter.StartsWith('!')).Select(filter => new Regex(filter[1..], RegexOptions.CultureInvariant)).ToList();
        var matches = items
            .Where(item => wanted.Count == 0 || wanted.Exists(filter => filter.IsMatch(nameOf(item))))
            .Where(item => !unwanted.Exists(filter => filter.IsMatch(nameOf(item))))
            .ToList();

        // Checking nothing, because of a typo, must not look like success.
        return matches.Count > 0 || filters.Count == 0 ? matches : throw new ArgumentException($"No test matches --filter {string.Join(", ", filters)}.");
    }

    // How to start this program. For a script, the -- keeps dotnet from taking options such as -f for itself.
    private string ProgramIn(string directory, Func<string, string> quote) =>
        script is not null ? $"dotnet {quote(GetRelativePath(directory, script))} --"
        : isLocalTool ? "dotnet betterernet"
        : "betterernet";

    // How to record what the current command only checks.
    private string StartCommand(BettererCommandLine line) =>
        $"{ProgramIn(currentDirectory, Quote)} start"
        + (line.Config is null ? string.Empty : $" --config {Quote(line.Config)}")
        + (line.Results is null ? string.Empty : $" --results {Quote(line.Results)}");

    private static string GetRelativePath(string directory, string path) =>
        Path.GetRelativePath(directory, path).Replace(Path.DirectorySeparatorChar, '/');

    private static string Quote(string path) => path.Contains(' ') ? $"\"{path}\"" : path;

    // Git replaces what starts with a %, and lets sh run the rest. In these quotes, only the quote itself has a meaning there.
    private static string QuoteForGit(string path) => $"'{path.Replace("'", @"'\''").Replace("%", "%%")}'";

    // The top of the repository, or the directory itself if it belongs to none.
    private static string TopOf(string directory) => BettererRepositoryPath.FindRoot(directory) ?? directory;

    private static void RunGit(string directory, params string[] arguments)
    {
        using var git = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = directory })!;
        git.WaitForExit();
        if (git.ExitCode != 0)
        {
            throw new IOException($"`git {string.Join(' ', arguments)}` failed.");
        }
    }

    private string? GetFullPath(string? path) => path is null ? null : Path.GetFullPath(path, currentDirectory);

    /// <param name="Tests">The tests of the configuration and of the script.</param>
    /// <param name="Config">The configuration, if there is one.</param>
    /// <param name="BaseDirectory">Its directory, or else the one of the script or the current one.</param>
    /// <param name="ResultsPath">The results file.</param>
    private sealed record Suite(IReadOnlyList<BettererTest> Tests, string? Config, string BaseDirectory, string ResultsPath);
}
