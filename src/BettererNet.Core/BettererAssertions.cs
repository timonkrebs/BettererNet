using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// Framework-agnostic orchestration shared by the test-framework adapters. Runs a test against the
/// shared results file and invokes <c>fail</c> (which is expected to throw the test framework's
/// assertion) when the result is new without opt-in, regresses, or expires. Improvements ratchet
/// the baseline, down to an empty one for a clean result.
/// </summary>
public static class BettererAssertions
{
    // One async gate per results file so parallel test collections serialise their read-modify-write.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileLocks = new(StringComparer.Ordinal);

    // BETTERER_UPDATE=1 records new baselines and accepts regressions (betterer's --update).
    private static bool UpdateRequested =>
        Environment.GetEnvironmentVariable("BETTERER_UPDATE") is "1" or "true" or "TRUE";

    /// <summary>Assert over a reported set of issue names (the <see cref="BettererResult"/> shape).</summary>
    public static Task AssertAsync(string testName, string resultsPath, BettererResult result, bool allowFirstFailure, Action<string> fail)
    {
        var issues = result.FailingTypeNames;
        var test = new BettererTest<List<string>>(
            testName,
            () => new List<string>(issues),
            BettererConstraints.SetBased<string>(),
            JsonBettererSerializer<List<string>>.Instance);
        return AssertAsync(resultsPath, test, allowFirstFailure, fail);
    }

    /// <summary>Assert over any engine test, keyed by <see cref="IBettererTest.Name"/>.</summary>
    public static async Task AssertAsync(string resultsPath, IBettererTest test, bool allowFirstFailure, Action<string> fail)
    {
        var update = UpdateRequested;
        var gate = FileLocks.GetOrAdd(resultsPath, static _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var resultsFile = await BettererResultsFile.LoadAsync(resultsPath).ConfigureAwait(false);
            resultsFile.TryGet(test.Name, out var baselineValue);
            var summary = await test.RunAsync(baselineValue, new BettererRunContext { Update = update }).ConfigureAwait(false);

            if (summary.Status == BettererRunStatus.Skipped)
            {
                return;
            }

            if (summary.Status == BettererRunStatus.Failed)
            {
                ExceptionDispatchInfo.Throw(summary.Error!);
            }

            // Existing issues need an opt-in the first time. A clean result does not, but is recorded too:
            // without a baseline, the next regression would look like a first run.
            var isAccepted = summary.Baseline is not null || allowFirstFailure || update || IsEmpty(summary.Result);

            async Task RecordAsync()
            {
                if (summary.ShouldUpdateResults && resultsFile.Set(test.Name, summary.Result))
                {
                    await resultsFile.SaveAsync().ConfigureAwait(false);
                }
            }

            switch (summary.Status)
            {
                case BettererRunStatus.New when !isAccepted:
                    fail($"Betterer test '{test.Name}' has results and no baseline. Run with " +
                        "allowFirstFailure: true or set BETTERER_UPDATE=1 to accept them.");
                    return;

                case BettererRunStatus.Expired:
                    if (isAccepted)
                    {
                        await RecordAsync().ConfigureAwait(false);
                    }

                    fail($"Betterer test '{test.Name}' did not meet its goal by its deadline of " +
                        $"{summary.Deadline?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}. Meet the goal, or move the deadline.");
                    return;

                case BettererRunStatus.Worse:
                    fail(summary.IsOverBudget
                        ? $"Betterer test '{test.Name}' is over budget: {BettererCount.Of(summary.Result)} " +
                            $"exceeds the budget of {summary.Budget}."
                        : $"Betterer test '{test.Name}' got worse than its recorded baseline. Fix the " +
                            "regression, or set BETTERER_UPDATE=1 to accept it.");
                    return;

                default:
                    await RecordAsync().ConfigureAwait(false);
                    return;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// The default key of a test: the calling file and member. The member name alone would let tests of
    /// the same name in two classes overwrite each other's baseline.
    /// </summary>
    /// <param name="callerFilePath">The calling source file, as given by <see cref="CallerFilePathAttribute"/>.</param>
    /// <param name="callerMemberName">The calling member, as given by <see cref="CallerMemberNameAttribute"/>.</param>
    public static string DefaultTestName(string callerFilePath, string callerMemberName) =>
        $"{Path.GetFileNameWithoutExtension(callerFilePath.Replace('\\', '/'))}.{callerMemberName}";

    /// <summary>The directory of the test project, used for the default results-file path.</summary>
    /// <param name="callerFilePath">A source file of the test project. Defaults to the calling one.</param>
    /// <exception cref="DirectoryNotFoundException">The project directory cannot be determined.</exception>
    public static string FindProjectDirectory([CallerFilePath] string callerFilePath = "")
    {
        // Normally the parent of bin/. With the SDK's artifacts layout that parent is artifacts/, which is
        // no project directory (and usually ignored by git), so go by the calling source file instead.
        var bin = Ancestors(AppContext.BaseDirectory).FirstOrDefault(directory =>
            string.Equals(directory.Name, "bin", StringComparison.OrdinalIgnoreCase) && IsProjectDirectory(directory.Parent));

        return bin?.Parent!.FullName
            ?? SourceFileCandidates(callerFilePath)
                .Where(File.Exists)
                .SelectMany(file => Ancestors(Path.GetDirectoryName(file)!))
                .FirstOrDefault(IsProjectDirectory)?.FullName
            ?? throw new DirectoryNotFoundException(
                $"Cannot find the test project's directory for {BettererResultsFile.DefaultFileName}. Pass resultsPath to the Betterer constructor.");
    }

    private static IEnumerable<string> SourceFileCandidates(string callerFilePath)
    {
        yield return callerFilePath;

        // CI builds with ContinuousIntegrationBuild record source paths as /_/<path in the repository>.
        if (callerFilePath.StartsWith("/_", StringComparison.Ordinal) && callerFilePath.IndexOf('/', 1) is > 0 and var root)
        {
            foreach (var directory in Ancestors(AppContext.BaseDirectory))
            {
                yield return Path.Combine(directory.FullName, callerFilePath[(root + 1)..]);
            }
        }
    }

    private static IEnumerable<DirectoryInfo> Ancestors(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
        {
            yield return directory;
        }
    }

    private static bool IsProjectDirectory(DirectoryInfo? directory) =>
        directory is { Exists: true } && directory.EnumerateFiles("*.*proj").Any();

    private static bool IsEmpty(JsonNode? node) => node switch
    {
        null => true,
        JsonArray array => array.Count == 0,
        JsonObject obj => obj.Count == 0,
        _ => false,
    };
}
