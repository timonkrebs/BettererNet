using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// Runs a suite of tests against a results file using Betterer's default semantics: new results
/// are recorded, improvements ratchet the baseline, and regressions fail the suite without
/// overwriting the baseline (unless <see cref="BettererRunContext.Update"/> is set).
/// </summary>
public static class BettererRunner
{
    /// <summary>Run the tests against the results file and return one summary per test, in order.</summary>
    /// <param name="tests">The tests to run.</param>
    /// <param name="resultsFile">The baseline to compare against, and to update when <paramref name="write"/> is set.</param>
    /// <param name="context">Run options such as update mode. Defaults to a plain run.</param>
    /// <param name="write">
    /// Whether to persist new and improved results. Pass <c>false</c> for a read-only (CI) run: the file
    /// is left untouched and the tests it no longer matches are listed in
    /// <see cref="BettererSuiteSummary.OutOfDateTests"/>.
    /// </param>
    /// <param name="maxDegreeOfParallelism">How many tests may run concurrently. 1 (the default) runs them one after another.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="ArgumentException">Two tests have the same name.</exception>
    public static async Task<BettererSuiteSummary> RunAsync(
        IEnumerable<IBettererTest> tests,
        BettererResultsFile resultsFile,
        BettererRunContext? context = null,
        bool write = true,
        int maxDegreeOfParallelism = 1,
        CancellationToken cancellationToken = default)
    {
        context = context?.Copy() ?? new BettererRunContext();

        var testList = tests.ToList();
        if (testList.CountBy(test => test.Name, StringComparer.Ordinal).FirstOrDefault(name => name.Value > 1).Key is { } duplicate)
        {
            // Results are stored by name, so these tests would overwrite each other's baseline.
            throw new ArgumentException($"Test names must be unique, but '{duplicate}' is used more than once.");
        }

        var summaries = new BettererRunSummary[testList.Count];

        async Task RunAtAsync(int index)
        {
            var test = testList[index];
            resultsFile.TryGet(test.Name, out var baseline);
            try
            {
                summaries[index] = await test.RunAsync(baseline, context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                // For example a goal that throws. The other tests can still be checked.
                summaries[index] = BettererRunSummary.Failed(test.Name, error);
            }
        }

        if (maxDegreeOfParallelism <= 1 || testList.Count <= 1)
        {
            for (var index = 0; index < testList.Count; index++)
            {
                await RunAtAsync(index).ConfigureAwait(false);
            }
        }
        else
        {
            using var throttle = new SemaphoreSlim(maxDegreeOfParallelism);
            await Task.WhenAll(Enumerable.Range(0, testList.Count).Select(async index =>
            {
                await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    // Most tests are synchronous functions, which would run one after another on this thread.
                    await Task.Run(() => RunAtAsync(index), cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    throttle.Release();
                }
            })).ConfigureAwait(false);
        }

        // Apply results single-threaded so the file stays consistent.
        var resultsChanged = false;
        var outOfDate = new List<string>();
        for (var i = 0; i < testList.Count; i++)
        {
            var summary = summaries[i];
            if (summary.ShouldUpdateResults && summary.Result is not null)
            {
                if (write)
                {
                    resultsChanged |= resultsFile.Set(summary.Name, summary.Result);
                }
                else if (resultsFile.WouldChange(summary.Name, summary.Result))
                {
                    // A read-only run leaves the file alone, so remember that it no longer matches.
                    outOfDate.Add(summary.Name);
                }
            }
        }

        if (write && resultsChanged)
        {
            await resultsFile.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        return new BettererSuiteSummary { Runs = summaries.ToList(), OutOfDateTests = outOfDate };
    }
}
