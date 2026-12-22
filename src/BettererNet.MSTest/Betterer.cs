using System.Runtime.CompilerServices;

namespace BettererNet;

/// <summary>
/// MSTest adapter for Betterer. A thin wrapper over <see cref="BettererAssertions"/> that fails the
/// MSTest test (with a <see cref="BettererAssertionException"/>) when a result is new without opt-in,
/// regresses, or expires.
/// </summary>
public sealed class Betterer
{
    private readonly string _testName;
    private readonly string _resultsPath;

    /// <param name="testName">
    /// The key the result is stored under. Defaults to the calling file and test method (<c>FileName.Method</c>).
    /// </param>
    /// <param name="resultsPath">
    /// Path to the results file. Defaults to <c>.betterer.results</c> in the test project directory.
    /// </param>
    /// <param name="callerMember">Supplied by the compiler.</param>
    /// <param name="callerFile">Supplied by the compiler.</param>
    public Betterer(
        string? testName = null,
        string? resultsPath = null,
        [CallerMemberName] string callerMember = "",
        [CallerFilePath] string callerFile = "")
    {
        _testName = testName ?? BettererAssertions.DefaultTestName(callerFile, callerMember);
        _resultsPath = resultsPath ?? Path.Combine(BettererAssertions.FindProjectDirectory(callerFile), BettererResultsFile.DefaultFileName);
    }

    /// <summary>Assert that the reported issues introduce nothing not already in the baseline.</summary>
    public Task AssertAsync(BettererResult testResult, bool allowFirstFailure = false) =>
        BettererAssertions.AssertAsync(_testName, _resultsPath, testResult, allowFirstFailure, message => throw new BettererAssertionException(message));

    /// <summary>Run any Betterer test (counting, file, custom) and assert it did not get worse.</summary>
    public Task AssertAsync(IBettererTest test, bool allowFirstFailure = false) =>
        BettererAssertions.AssertAsync(_resultsPath, test, allowFirstFailure, message => throw new BettererAssertionException(message));
}
