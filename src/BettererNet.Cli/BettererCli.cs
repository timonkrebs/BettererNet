using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BettererNet.Cli;

/// <summary>The CLI commands, built on <see cref="BettererRunner"/>. Each returns a process exit code.</summary>
public static class BettererCli
{
    /// <summary>
    /// Parse arguments and dispatch to a command. Returns 0 on success, 1 when a check failed, and 2 when
    /// nothing could be checked, e.g. for unknown options or an unreadable results file.
    /// </summary>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, IEnumerable<IBettererTest> tests, CancellationToken cancellationToken = default)
    {
        try
        {
            return await DispatchAsync(args, tests, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
        {
            // The input is at fault (a damaged results file, duplicate test names), so spare the stack trace.
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static async Task<int> DispatchAsync(IReadOnlyList<string> args, IEnumerable<IBettererTest> tests, CancellationToken cancellationToken)
    {
        if (args.Count > 0 && args[0] == "merge")
        {
            return await MergeAsync(args, cancellationToken).ConfigureAwait(false);
        }

        if (args.Count > 0 && args[0] == "init")
        {
            return Init(Directory.GetCurrentDirectory(), args.Contains("--automerge"));
        }

        var (command, options, error) = Parse(args);
        if (error is not null)
        {
            Console.Error.WriteLine(error);
            return 2;
        }

        return command switch
        {
            "start" => await StartAsync(tests, options, cancellationToken).ConfigureAwait(false),
            "ci" => await CiAsync(tests, options, cancellationToken).ConfigureAwait(false),
            "precommit" => await PrecommitAsync(tests, options, cancellationToken).ConfigureAwait(false),
            "watch" => await WatchAsync(tests, options, cancellationToken).ConfigureAwait(false),
            "results" => await ResultsAsync(tests, options, cancellationToken: cancellationToken).ConfigureAwait(false),
            _ => Unknown(command),
        };
    }

    /// <summary>Run tests, record improvements, and fail if anything got worse.</summary>
    public static async Task<int> StartAsync(IEnumerable<IBettererTest> tests, BettererCliOptions options, CancellationToken cancellationToken = default)
    {
        var reporter = ResolveReporter(options);
        if (Select(tests, options) is not { Count: > 0 } selected)
        {
            return 2;
        }

        var resultsFile = await BettererResultsFile.LoadAsync(options.ResultsPath, cancellationToken).ConfigureAwait(false);
        var cache = await LoadCacheAsync(options, cancellationToken).ConfigureAwait(false);
        var context = new BettererRunContext { Update = options.Update };

        var summary = await BettererRunner
            .RunAsync(selected, resultsFile, context, write: true, maxDegreeOfParallelism: options.Workers, cache: cache, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        Report(reporter, summary);
        return summary.IsFailure ? 1 : 0;
    }

    /// <summary>Run tests without writing and fail if the results file is out of date or regressed.</summary>
    public static async Task<int> CiAsync(IEnumerable<IBettererTest> tests, BettererCliOptions options, CancellationToken cancellationToken = default)
    {
        var reporter = ResolveReporter(options);
        if (Select(tests, options) is not { Count: > 0 } selected)
        {
            return 2;
        }

        var resultsFile = await BettererResultsFile.LoadAsync(options.ResultsPath, cancellationToken).ConfigureAwait(false);
        var cache = await LoadCacheAsync(options, cancellationToken).ConfigureAwait(false);

        var summary = await BettererRunner
            .RunAsync(selected, resultsFile, new BettererRunContext(), write: false, maxDegreeOfParallelism: options.Workers, cache: cache, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        Report(reporter, summary);

        // CI fails when a test regressed, or when the results file is out of date: a run that writes
        // would change it, so the updated file was never committed. The run status alone cannot tell
        // (a test that met its goal reports Complete on every run), hence the check on the file.
        return summary.IsFailure || summary.IsOutOfDate ? 1 : 0;
    }

    /// <summary>Run like <see cref="StartAsync"/>, then <c>git add</c> the results file when it passes.</summary>
    public static async Task<int> PrecommitAsync(IEnumerable<IBettererTest> tests, BettererCliOptions options, CancellationToken cancellationToken = default)
    {
        var code = await StartAsync(tests, options, cancellationToken).ConfigureAwait(false);
        if (code == 0 && File.Exists(options.ResultsPath))
        {
            TryGit($"add \"{options.ResultsPath}\"", Directory.GetCurrentDirectory());
        }

        return code;
    }

    /// <summary>
    /// Sum up the results file without running a test: how many issues each test has, which are the most frequent,
    /// and which files or folders have the most.
    /// </summary>
    public static async Task<int> ResultsAsync(
        IEnumerable<IBettererTest> tests, BettererCliOptions options, TextWriter? output = null, CancellationToken cancellationToken = default)
    {
        output ??= Console.Out;
        var resultsFile = await BettererResultsFile.LoadAsync(options.ResultsPath, cancellationToken).ConfigureAwait(false);
        var results = Filter(resultsFile.Results, result => result.Key, options.Filters).ToList();
        if (results.Count == 0 && options.Filters.Count > 0)
        {
            Console.Error.WriteLine(DescribeNoMatch(options));
            return 2;
        }

        var testsByName = tests.ToLookup(test => test.Name, StringComparer.Ordinal);
        output.WriteLine($"Results file: {Path.GetFullPath(options.ResultsPath)}");
        output.WriteLine($"Tracked tests: {results.Count}");
        foreach (var (name, value) in results)
        {
            var test = testsByName[name].FirstOrDefault();
            var owner = test?.Owner is { } person ? $" (owner: {person})" : "";
            var budget = test?.Budget is { } limit ? $", budget: {limit}" : "";
            output.WriteLine($"  - {name}{owner}: {Describe(value)}{budget}");
            BettererResultsOverview.Write(output, value);
        }

        return 0;
    }

    /// <summary>
    /// Run once, then re-run whenever a <c>.cs</c> file under the current directory changes, except in <c>bin</c> and <c>obj</c>.
    /// </summary>
    public static async Task<int> WatchAsync(IEnumerable<IBettererTest> tests, BettererCliOptions options, CancellationToken cancellationToken = default)
    {
        var testList = tests.ToList();
        if (await StartAsync(testList, options, cancellationToken).ConfigureAwait(false) == 2)
        {
            return 2; // no tests to run, whatever changes
        }

        using var watcher = new FileSystemWatcher(Directory.GetCurrentDirectory())
        {
            IncludeSubdirectories = true,
            Filter = "*.cs",
            EnableRaisingEvents = true,
        };

        using var signal = new SemaphoreSlim(0);
        void OnChange(object _, FileSystemEventArgs change)
        {
            // A test may build the code, and the files that this generates must not start the next run.
            if (change.Name?.Split('/', '\\').Any(folder => folder is "bin" or "obj") != true)
            {
                signal.Release();
            }
        }

        watcher.Changed += OnChange;
        watcher.Created += OnChange;
        watcher.Deleted += OnChange;
        watcher.Renamed += OnChange;

        Console.WriteLine("Watching for changes (Ctrl+C to stop)...");
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await signal.WaitAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(300, cancellationToken).ConfigureAwait(false); // debounce a burst of edits
                while (signal.CurrentCount > 0)
                {
                    await signal.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                await StartAsync(testList, options, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }

        return 0;
    }

    /// <summary>
    /// Resolve a results-file merge. Git-driver form: <c>merge &lt;base&gt; &lt;ours&gt; &lt;theirs&gt;</c>;
    /// manual form: <c>merge &lt;ours&gt; &lt;theirs&gt;</c>. Both write to <c>ours</c>.
    /// </summary>
    public static async Task<int> MergeAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default)
    {
        var files = args.Skip(1).Where(arg => !arg.StartsWith('-')).ToList();
        string? origin;
        string ours, theirs;
        if (files.Count >= 3)
        {
            (origin, ours, theirs) = (files[0], files[1], files[2]);
        }
        else if (files.Count == 2)
        {
            (origin, ours, theirs) = (null, files[0], files[1]);
        }
        else
        {
            Console.Error.WriteLine("Usage: merge [<base>] <ours> <theirs>");
            return 2;
        }

        await BettererResultsMerge.MergeFilesAsync(ours, theirs, ours, origin, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Scaffold a starter <c>betterer.json</c> and, with <paramref name="automerge"/>, configure the git merge driver.</summary>
    public static int Init(string directory, bool automerge = false)
    {
        var configPath = Path.Combine(directory, "betterer.json");
        if (File.Exists(configPath))
        {
            Console.WriteLine($"{configPath} already exists.");
        }
        else
        {
            File.WriteAllText(configPath, ConfigTemplate);
            Console.WriteLine($"Created {configPath}.");
        }

        if (automerge)
        {
            ConfigureAutomerge(directory);
            Console.WriteLine("Configured automerge for .betterer.results (.gitattributes + git merge driver).");
        }

        Console.WriteLine("Run: betterernet start   (betterer.json is auto-detected; richer tests can use a compiled config via --config)");
        return 0;
    }

    /// <summary>Parse args into a command name and options. Returns an error message for bad input.</summary>
    public static (string Command, BettererCliOptions Options, string? Error) Parse(IReadOnlyList<string> args)
    {
        var command = "start";
        var commandSet = false;
        var results = BettererResultsFile.DefaultFileName;
        string? configPath = null;
        var filters = new List<string>();
        var workers = 1;
        string? reporter = null;
        string? sarifPath = null;
        string? markdownPath = null;
        string? historyPath = null;
        string? cachePath = null;
        bool update = false, strict = false, silent = false;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "-r" or "--results":
                    if (++i >= args.Count)
                    {
                        return (command, new BettererCliOptions(), "Missing value for --results.");
                    }

                    results = args[i];
                    break;

                case "-c" or "--config":
                    if (++i >= args.Count)
                    {
                        return (command, new BettererCliOptions(), "Missing value for --config.");
                    }

                    configPath = args[i];
                    break;

                case "-f" or "--filter":
                    if (++i >= args.Count)
                    {
                        return (command, new BettererCliOptions(), "Missing value for --filter.");
                    }

                    filters.Add(args[i]);
                    break;

                case "-w" or "--workers":
                    if (++i >= args.Count || !int.TryParse(args[i], out workers) || workers < 1)
                    {
                        return (command, new BettererCliOptions(), "Invalid value for --workers (expected a positive integer).");
                    }

                    break;

                case "-u" or "--update":
                    update = true;
                    break;

                case "--strict":
                    strict = true;
                    break;

                case "-s" or "--silent":
                    silent = true;
                    break;

                case "--sarif":
                    if (++i >= args.Count)
                    {
                        return (command, new BettererCliOptions(), "Missing value for --sarif.");
                    }

                    sarifPath = args[i];
                    break;

                case "--markdown":
                    if (++i >= args.Count)
                    {
                        return (command, new BettererCliOptions(), "Missing value for --markdown.");
                    }

                    markdownPath = args[i];
                    break;

                case "--history":
                    if (++i >= args.Count)
                    {
                        return (command, new BettererCliOptions(), "Missing value for --history.");
                    }

                    historyPath = args[i];
                    break;

                case "--cache":
                    cachePath = BettererCache.DefaultFileName;
                    break;

                case "--cache-path":
                    if (++i >= args.Count)
                    {
                        return (command, new BettererCliOptions(), "Missing value for --cache-path.");
                    }

                    cachePath = args[i];
                    break;

                case "-R" or "--reporter":
                    if (++i >= args.Count)
                    {
                        return (command, new BettererCliOptions(), "Missing value for --reporter.");
                    }

                    reporter = args[i].ToLowerInvariant();
                    if (reporter is not ("azure" or "github" or "console" or "silent"))
                    {
                        return (command, new BettererCliOptions(), $"Unknown reporter '{args[i]}'. Expected: console, github, azure, silent.");
                    }

                    break;

                default:
                    if (arg.StartsWith('-'))
                    {
                        return (command, new BettererCliOptions(), $"Unknown option '{arg}'.");
                    }

                    if (commandSet)
                    {
                        return (command, new BettererCliOptions(), $"Unexpected argument '{arg}'.");
                    }

                    command = arg;
                    commandSet = true;
                    break;
            }
        }

        var options = new BettererCliOptions
        {
            ResultsPath = results,
            ConfigPath = configPath,
            Filters = filters,
            Update = update,
            Strict = strict,
            Silent = silent,
            Workers = workers,
            ReporterName = reporter,
            SarifPath = sarifPath,
            MarkdownPath = markdownPath,
            HistoryPath = historyPath,
            CachePath = cachePath,
        };
        return (command, options, null);
    }

    // Filter patterns are user-provided; compile each once with a match timeout so a pathological
    // pattern can't hang the CLI via catastrophic backtracking (ReDoS).
    private static readonly TimeSpan FilterTimeout = TimeSpan.FromSeconds(1);

    private static async Task<BettererCache?> LoadCacheAsync(BettererCliOptions options, CancellationToken cancellationToken)
    {
        if (options.CachePath is null)
        {
            return null;
        }

        // A fingerprint covers the inputs of a test. Its settings are in the config: in the file itself, or in
        // the code of a compiled config and its dependencies.
        var definition = options.ConfigPath is not { } config ? null
            : BettererConfigFile.IsConfigFile(config) ? BettererFileFingerprint.Compute([config])
            : BettererFileFingerprint.Compute(Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(config))!, "*.dll"));

        return await BettererCache.LoadAsync(options.CachePath, definition, cancellationToken).ConfigureAwait(false);
    }

    // Checking nothing must not look like success, e.g. in the wrong directory or with a typo in a filter.
    private static List<IBettererTest> Select(IEnumerable<IBettererTest> tests, BettererCliOptions options)
    {
        var all = tests.ToList();
        var selected = Filter(all, test => test.Name, options.Filters).ToList();
        if (selected.Count == 0)
        {
            Console.Error.WriteLine(
                all.Count > 0 ? DescribeNoMatch(options)
                : options.ConfigPath is not null ? $"'{options.ConfigPath}' defines no tests."
                : "No betterer.json found in the current directory. Pass --config, or create one with `betterernet init`.");
        }

        return selected;
    }

    private static string DescribeNoMatch(BettererCliOptions options) => $"No test matches --filter {string.Join(", ", options.Filters)}.";

    private static IEnumerable<T> Filter<T>(IEnumerable<T> tests, Func<T, string> nameOf, IReadOnlyList<string> filters)
    {
        if (filters.Count == 0)
        {
            return tests;
        }

        var positives = new List<Regex>();
        var negatives = new List<Regex>();
        foreach (var filter in filters)
        {
            if (filter.StartsWith('!'))
            {
                negatives.Add(CreateFilter(filter[1..]));
            }
            else
            {
                positives.Add(CreateFilter(filter));
            }
        }

        return tests.Where(test =>
            !negatives.Any(pattern => pattern.IsMatch(nameOf(test))) &&
            (positives.Count == 0 || positives.Any(pattern => pattern.IsMatch(nameOf(test)))));
    }

    private static Regex CreateFilter(string pattern)
    {
        try
        {
            return new Regex(pattern, RegexOptions.None, FilterTimeout);
        }
        catch (ArgumentException exception)
        {
            throw new ArgumentException($"Invalid value for --filter: {exception.Message}", exception);
        }
    }

    private static IBettererReporter ResolveReporter(BettererCliOptions options)
    {
        if (options.Reporter is not null)
        {
            return options.Reporter;
        }

        // The paths in the results start at betterer.json, or usually at the current directory with a compiled config.
        var baseDirectory = options.ConfigPath is { } config && BettererConfigFile.IsConfigFile(config)
            ? Path.GetDirectoryName(Path.GetFullPath(config))
            : null;

        IBettererReporter primary = options.Silent
            ? new BettererSilentReporter()
            : options.ReporterName?.ToLowerInvariant() switch
            {
                "azure" => new BettererAzurePipelinesReporter(OpenUtf8Output(), baseDirectory: baseDirectory),
                "github" => new BettererGitHubActionsReporter(OpenUtf8Output(), baseDirectory: baseDirectory),
                "silent" => new BettererSilentReporter(),
                _ => new BettererConsoleReporter(),
            };

        var extras = new List<IBettererReporter>();
        if (!string.IsNullOrEmpty(options.SarifPath))
        {
            extras.Add(new BettererSarifReporter(options.SarifPath));
        }

        if (!string.IsNullOrEmpty(options.MarkdownPath))
        {
            extras.Add(new BettererMarkdownReporter(options.MarkdownPath));
        }

        if (!string.IsNullOrEmpty(options.HistoryPath))
        {
            extras.Add(new BettererHistoryReporter(options.HistoryPath));
        }

        return extras.Count == 0 ? primary : new BettererCompositeReporter(extras.Prepend(primary).ToArray());
    }

    // CI systems read UTF-8, but on Windows Console.Out writes in the code page of the console.
    private static TextWriter OpenUtf8Output() => new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };

    private static void Report(IBettererReporter reporter, BettererSuiteSummary summary)
    {
        foreach (var run in summary.Runs)
        {
            reporter.ReportRun(run);
        }

        reporter.ReportSuite(summary);
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"Unknown command '{command}'. Expected: init, start, ci, watch, precommit, results, merge.");
        return 2;
    }

    private static string Describe(JsonNode value) => value switch
    {
        JsonArray array => $"{array.Count} issue(s)",
        JsonObject obj => $"{obj.Sum(pair => pair.Value is JsonArray array ? array.Count : 0)} issue(s) across {obj.Count} file(s)",
        _ => value.ToJsonString(),
    };

    private static void ConfigureAutomerge(string directory)
    {
        var attributesPath = Path.Combine(directory, ".gitattributes");
        const string entry = ".betterer.results merge=betterer";
        var existing = File.Exists(attributesPath) ? File.ReadAllText(attributesPath) : string.Empty;
        if (!existing.Contains(entry, StringComparison.Ordinal))
        {
            var prefix = existing.Length > 0 && !existing.EndsWith('\n') ? "\n" : string.Empty;
            File.AppendAllText(attributesPath, $"{prefix}{entry}\n");
        }

        TryGit("config merge.betterer.driver \"betterernet merge %O %A %B\"", directory);
    }

    private const int GitTimeoutMilliseconds = 10_000;

    private static void TryGit(string arguments, string workingDirectory)
    {
        try
        {
            var startInfo = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
            };
            startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0"; // never block on an interactive prompt

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return;
            }

            if (!process.WaitForExit(GitTimeoutMilliseconds))
            {
                process.Kill(entireProcessTree: true); // best effort: don't let a stuck git hang us
            }
        }
        catch
        {
            // Best effort: commands still succeed even if git is missing, slow, or blocked.
        }
    }

    private const string ConfigTemplate = """
        {
          "$schema": "https://raw.githubusercontent.com/timonkrebs/BettererNet/main/src/BettererNet.Cli/betterer.schema.json",
          "results": ".betterer.results",
          "tests": {
            "NoTodos": { "type": "regex", "pattern": "TODO", "includes": ["**/*.cs"] }
          }
        }
        """;
}
