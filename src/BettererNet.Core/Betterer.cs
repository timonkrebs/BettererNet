using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace BettererNet;

/// <summary>
/// Checks tests from within a test framework. It works with every framework, because it reports a problem by throwing a
/// <see cref="BettererAssertionException"/>.
/// </summary>
/// <remarks>
/// On a developer machine, progress is recorded in the results file. On a CI system the file is only read, so progress
/// that is not committed fails: nobody would keep it otherwise. With the environment variable <c>BETTERER_UPDATE=1</c>,
/// everything is accepted and recorded as it is now.
/// </remarks>
public sealed class Betterer
{
    // Most CI systems set CI. The others are Azure Pipelines, TeamCity and Jenkins.
    private static readonly string[] CiVariables = ["CI", "TF_BUILD", "TEAMCITY_VERSION", "JENKINS_URL"];

    // Which line of code uses which name in which results file.
    private static readonly ConcurrentDictionary<(string ResultsPath, string Name), string> Names = new();

    /// <summary>
    /// The directory in which relative paths start. It is itself relative to the directory of the test project, which is
    /// the default.
    /// </summary>
    public string BaseDirectory { get; init; } = ".";

    /// <summary>The results file. Defaults to <c>.betterer.results</c> in <see cref="BaseDirectory"/>.</summary>
    public string ResultsPath { get; init; } = BettererResultsFile.DefaultFileName;

    /// <summary>Reads an environment variable. Tests replace it.</summary>
    internal Func<string, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>Run a test and assert that its result did not get worse.</summary>
    /// <param name="test">The test. Two lines of code cannot use the same name.</param>
    /// <param name="allowFirstFailure">Whether to accept the issues that are there in the first run.</param>
    /// <param name="callerFile">Supplied by the compiler.</param>
    /// <param name="callerLine">Supplied by the compiler.</param>
    /// <exception cref="BettererAssertionException">The result is not accepted. The message says why.</exception>
    public async Task AssertAsync(
        BettererTest test,
        bool allowFirstFailure = false,
        [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0)
    {
        var baseDirectory = Path.IsPathFullyQualified(BaseDirectory)
            ? BaseDirectory
            : Path.GetFullPath(BaseDirectory, BettererProjectDirectory.Find(callerFile, AppContext.BaseDirectory));
        var resultsPath = Path.GetFullPath(ResultsPath, baseDirectory);

        var place = $"{callerFile}:{callerLine}";
        if (Names.GetOrAdd((resultsPath, test.Name), place) is var other && other != place)
        {
            throw new InvalidOperationException(
                $"Two tests are called '{test.Name}': {other} and {place}. Results are stored by name, so give one of them another.");
        }

        var update = Variable("BETTERER_UPDATE")?.ToLowerInvariant() is "1" or "true";
        var isCi = CiVariables.Any(name => Variable(name)?.ToLowerInvariant() is not (null or "" or "0" or "false"));
        var options = new BettererRunOptions
        {
            BaseDirectory = baseDirectory,
            Update = update,
            AcceptsNew = allowFirstFailure,
            IsReadOnly = isCi && !update,
        };

        var run = (await BettererRunner.RunAsync([test], resultsPath, options).ConfigureAwait(false))[0];
        if (run.Error is not null)
        {
            ExceptionDispatchInfo.Throw(run.Error);
        }

        if (run.IsFailure)
        {
            string?[] lines = [$"'{test.Name}' {run.Reason}.", .. run.ListNewIssues().Select(line => $"  {line}"), HintFor(run)];
            throw new BettererAssertionException(string.Join(Environment.NewLine, lines.OfType<string>()));
        }

        if (run.IsOutOfDate)
        {
            var difference = run.Baseline is null ? "is not in" : $"is better than the {run.Baseline} in";
            var numbers = run.Baseline?.Size == run.Result?.Size ? ", with better numbers in the messages" : null;
            throw new BettererAssertionException(
                $"'{test.Name}' {difference} the results file: {run.Result}{numbers}.{Environment.NewLine}" +
                $"Run the tests on your machine and commit {Path.GetFileName(resultsPath)}.");
        }
    }

    private static string? HintFor(BettererRunSummary run) => run switch
    {
        { Status: BettererRunStatus.Failed } => null,
        { IsOverBudget: true } => "Improve the result, or change the budget.",
        { Status: BettererRunStatus.Expired } => "Meet the goal, or move the deadline.",
        { Status: BettererRunStatus.New } => "Accept it with allowFirstFailure: true, or with the environment variable BETTERER_UPDATE=1.",
        _ => "Fix the regression, or accept it with the environment variable BETTERER_UPDATE=1.",
    };
}
