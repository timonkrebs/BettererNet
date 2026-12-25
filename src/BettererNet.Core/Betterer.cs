using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// Checks tests against the committed results file from within a test framework. It works with every framework,
/// because it reports a problem by throwing a <see cref="BettererAssertionException"/>.
/// </summary>
/// <remarks>
/// On a developer machine, an improvement is recorded in the results file. On a CI system the file is only read,
/// as by <c>betterernet ci</c>, so an improvement that is not committed fails: nobody would keep it otherwise.
/// With the environment variable <c>BETTERER_UPDATE=1</c>, regressions and first results are accepted and recorded.
/// </remarks>
public sealed class Betterer
{
    private const int MaxIssuesShown = 10;

    // Most CI systems set CI. The others are Azure Pipelines, TeamCity and Jenkins.
    private static readonly string[] CiVariables = ["CI", "TF_BUILD", "TEAMCITY_VERSION", "JENKINS_URL"];

    // Which line of code uses which name in which results file.
    private static readonly ConcurrentDictionary<(string ResultsPath, string Name), string> Names = new();

    private static readonly SemaphoreSlim Recording = new(1, 1);

    private readonly string _testName;
    private readonly string _resultsPath;

    /// <param name="testName">
    /// The key a <see cref="BettererResult"/> is stored under. Defaults to the calling file and method
    /// (<c>FileName.Method</c>). Every other test has a name of its own.
    /// </param>
    /// <param name="resultsPath">
    /// Path to the results file. Defaults to <c>.betterer.results</c> in the directory of the test project.
    /// </param>
    /// <param name="callerMember">Supplied by the compiler.</param>
    /// <param name="callerFile">Supplied by the compiler.</param>
    public Betterer(
        string? testName = null,
        string? resultsPath = null,
        [CallerMemberName] string callerMember = "",
        [CallerFilePath] string callerFile = "")
    {
        // The method alone would let two classes overwrite each other's baseline.
        _testName = testName ?? $"{Path.GetFileNameWithoutExtension(callerFile.Replace('\\', '/'))}.{callerMember}";
        _resultsPath = Path.GetFullPath(
            resultsPath ?? Path.Combine(BettererProjectDirectory.Find(callerFile), BettererResultsFile.DefaultFileName));
    }

    /// <summary>Reads an environment variable. Tests replace it.</summary>
    internal Func<string, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>Assert that the reported names contain none that is not in the baseline.</summary>
    /// <param name="result">The names that are currently reported.</param>
    /// <param name="allowFirstFailure">Whether to accept what is found without a baseline, i.e. on the first run.</param>
    /// <param name="callerFile">Supplied by the compiler.</param>
    /// <param name="callerLine">Supplied by the compiler.</param>
    public Task AssertAsync(
        BettererResult result,
        bool allowFirstFailure = false,
        [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0) =>
        AssertAsync(
            new BettererTest<List<string>>(_testName, () => [.. result.FailingTypeNames], BettererConstraints.SetBased<string>()),
            allowFirstFailure,
            callerFile,
            callerLine);

    /// <summary>Run a test and assert that its result did not get worse.</summary>
    /// <param name="test">The test. Its result is stored under its name.</param>
    /// <param name="allowFirstFailure">Whether to accept what is found without a baseline, i.e. on the first run.</param>
    /// <param name="callerFile">Supplied by the compiler.</param>
    /// <param name="callerLine">Supplied by the compiler.</param>
    /// <exception cref="BettererAssertionException">The result is not accepted. The message says why.</exception>
    public async Task AssertAsync(
        IBettererTest test,
        bool allowFirstFailure = false,
        [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0)
    {
        var place = $"{callerFile}:{callerLine}";
        if (Names.GetOrAdd((_resultsPath, test.Name), place) is var other && other != place)
        {
            throw new InvalidOperationException(
                $"Two tests are called '{test.Name}': {other} and {place}. Results are stored by name, so give one of them another.");
        }

        var update = Variable("BETTERER_UPDATE") is "1" or "true" or "TRUE";
        var isReadOnly = !update && CiVariables.Any(name => !string.IsNullOrEmpty(Variable(name)));

        // Other tests can run in the meantime, so this only reads.
        var results = await BettererResultsFile.LoadAsync(_resultsPath).ConfigureAwait(false);
        var suite = await BettererRunner
            .RunAsync([test], results, new BettererRunContext { Update = update }, write: false)
            .ConfigureAwait(false);
        var run = suite.Runs[0];
        if (run.Error is not null)
        {
            ExceptionDispatchInfo.Throw(run.Error);
        }

        // Issues need an opt-in the first time. A clean result does not, but is recorded too: without a baseline,
        // the next issue would look like a first run.
        var isAccepted = run.Baseline is not null || allowFirstFailure || update || IsClean(run.Result);
        if (suite.IsOutOfDate && isAccepted && !isReadOnly)
        {
            await RecordAsync(run).ConfigureAwait(false);
        }

        var problem = run switch
        {
            { IsFailure: true } => $"{run.Reason}{ListNewIssues(run)}{Environment.NewLine}{HintFor(run)}",
            _ when !isAccepted => $"'{run.Name}' has no baseline yet, and its result is not clean.{ListNewIssues(run)}" +
                $"{Environment.NewLine}Accept it with allowFirstFailure: true, or with the environment variable BETTERER_UPDATE=1.",
            _ when suite.IsOutOfDate && isReadOnly => $"'{run.Name}' {(run.Baseline is null ? "is not in" : "got better than")} " +
                $"the results file. Run the tests on your machine and commit {Path.GetFileName(_resultsPath)}.",
            _ => null,
        };

        if (problem is not null)
        {
            throw new BettererAssertionException(problem);
        }
    }

    private async Task RecordAsync(BettererRunSummary run)
    {
        await Recording.WaitAsync().ConfigureAwait(false);
        try
        {
            // Read again, because other tests may have recorded their results since.
            var results = await BettererResultsFile.LoadAsync(_resultsPath).ConfigureAwait(false);
            results.Set(run.Name, run.Result);
            await results.SaveAsync().ConfigureAwait(false);
        }
        finally
        {
            Recording.Release();
        }
    }

    private static string ListNewIssues(BettererRunSummary run)
    {
        var issues = BettererRunDiff.Describe(run);
        var lines = issues.Take(MaxIssuesShown).Select(issue => $"{Environment.NewLine}  + {issue}");
        return string.Concat(issues.Count > MaxIssuesShown ? lines.Append($"{Environment.NewLine}  ... and {issues.Count - MaxIssuesShown} more") : lines);
    }

    private static string HintFor(BettererRunSummary run) => run switch
    {
        { Status: BettererRunStatus.Expired } => "Meet the goal, or move the deadline.",
        { IsOverBudget: true } => "Fix some issues, or raise the budget.",
        _ => "Fix the regression, or accept it with the environment variable BETTERER_UPDATE=1.",
    };

    private static bool IsClean(JsonNode? result) => result switch
    {
        null => true,
        JsonArray array => array.Count == 0,
        JsonObject obj => obj.Count == 0,
        _ => result.ToJsonString() == "0",
    };
}
