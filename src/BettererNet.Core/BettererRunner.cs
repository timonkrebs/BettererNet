using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// Runs a suite of tests against a results file using Betterer's default semantics: new results
/// are recorded, improvements ratchet the baseline, and regressions fail the suite without
/// overwriting the baseline (unless <see cref="BettererRunContext.Update"/> is set). When a
/// <see cref="BettererCache"/> is supplied, tests whose inputs and baseline are unchanged are not run again.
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
    /// <param name="cache">Optional fingerprint cache used to skip tests whose inputs and baseline are unchanged.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="ArgumentException">Two tests have the same name.</exception>
    public static async Task<BettererSuiteSummary> RunAsync(
        IEnumerable<IBettererTest> tests,
        BettererResultsFile resultsFile,
        BettererRunContext? context = null,
        bool write = true,
        int maxDegreeOfParallelism = 1,
        BettererCache? cache = null,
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
        var fingerprints = new string?[testList.Count];
        var toRun = new List<int>();

        // Decide cache hits first (computes input fingerprints). A test whose fingerprint and baseline are
        // both unchanged since it last passed is skipped: its result is, by definition, the baseline.
        for (var i = 0; i < testList.Count; i++)
        {
            var test = testList[i];
            if (cache is not null && !test.IsSkipped)
            {
                fingerprints[i] = test.ComputeFingerprint();
                if (fingerprints[i] is { } fingerprint
                    && resultsFile.TryGet(test.Name, out var baseline)
                    && cache.TryGet(test.Name, out var cached) && cached == CacheEntry(fingerprint, baseline))
                {
                    summaries[i] = new BettererRunSummary
                    {
                        Name = test.Name,
                        Status = BettererRunStatus.Same,
                        Result = baseline,
                        Baseline = baseline,
                        ShouldUpdateResults = false,
                    };
                    continue;
                }
            }

            toRun.Add(i);
        }

        async Task RunAtAsync(int index)
        {
            var test = testList[index];
            resultsFile.TryGet(test.Name, out var baseline);
            summaries[index] = await test.RunAsync(baseline, context, cancellationToken).ConfigureAwait(false);
        }

        if (maxDegreeOfParallelism <= 1 || toRun.Count <= 1)
        {
            foreach (var index in toRun)
            {
                await RunAtAsync(index).ConfigureAwait(false);
            }
        }
        else
        {
            using var throttle = new SemaphoreSlim(maxDegreeOfParallelism);
            await Task.WhenAll(toRun.Select(async index =>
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

        // Apply results and cache writes single-threaded so both files stay consistent.
        var resultsChanged = false;
        var cacheChanged = false;
        var outOfDate = new List<string>();
        for (var i = 0; i < testList.Count; i++)
        {
            var summary = summaries[i];
            var isOutOfDate = false;
            if (summary.ShouldUpdateResults && summary.Result is not null)
            {
                if (write)
                {
                    resultsChanged |= resultsFile.Set(summary.Name, summary.Result);
                }
                else if (resultsFile.WouldChange(summary.Name, summary.Result))
                {
                    // A read-only run leaves the file alone, so remember that it no longer matches.
                    isOutOfDate = true;
                    outOfDate.Add(summary.Name);
                }
            }

            // Cache the fingerprint only when the baseline on disk reflects this result: not for a
            // failure, and not for a result a read-only run left unrecorded. Otherwise the next run
            // would skip the test and report the stale baseline as unchanged.
            if (cache is not null && fingerprints[i] is { } fingerprint && !summary.IsFailure && !isOutOfDate
                && resultsFile.TryGet(summary.Name, out var recorded)
                && cache.Set(summary.Name, CacheEntry(fingerprint, recorded)))
            {
                cacheChanged = true;
            }
        }

        if (write && resultsChanged)
        {
            await resultsFile.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cache is not null && cacheChanged)
        {
            await cache.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        return new BettererSuiteSummary { Runs = summaries.ToList(), OutOfDateTests = outOfDate };
    }

    // The baseline is part of the entry: the same inputs judged against another one may be a regression.
    private static string CacheEntry(string fingerprint, JsonNode baseline) =>
        BettererHash.Compute($"{fingerprint}\n{baseline.ToJsonString()}");
}
