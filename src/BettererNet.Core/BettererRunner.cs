namespace BettererNet;

/// <summary>What a run may do.</summary>
internal sealed record BettererRunOptions
{
    /// <summary>The directory in which relative paths start.</summary>
    public required string BaseDirectory { get; init; }

    /// <summary>Whether to accept results that got worse, and to record everything as it is now.</summary>
    public bool Update { get; init; }

    /// <summary>Whether to accept the first result of a test, whatever it is.</summary>
    public bool AcceptsNew { get; init; }

    /// <summary>Whether to leave the results file as it is.</summary>
    public bool IsReadOnly { get; init; }

    /// <summary>Called after each test.</summary>
    public Action<BettererRunSummary>? Finished { get; init; }
}

/// <summary>Runs tests one after the other, compares them with the results file and records progress there.</summary>
internal static class BettererRunner
{
    /// <exception cref="ArgumentException">Two tests have the same name, or one has a deadline but no goal.</exception>
    /// <exception cref="InvalidDataException">The results file is damaged.</exception>
    public static async Task<IReadOnlyList<BettererRunSummary>> RunAsync(
        IReadOnlyCollection<BettererTest> tests, string resultsPath, BettererRunOptions options)
    {
        if (tests.CountBy(test => test.Name, StringComparer.Ordinal).FirstOrDefault(name => name.Value > 1).Key is { } duplicate)
        {
            throw new ArgumentException($"Test names must be unique, but '{duplicate}' is used more than once.");
        }

        if (tests.FirstOrDefault(test => test.Deadline is not null && test.Goal is null) is { } aimless)
        {
            throw new ArgumentException($"'{aimless.Name}' has a deadline, but no goal to meet by then.");
        }

        // Tests can take long, so find out before that the file is damaged.
        BettererFileLock.Run(resultsPath, () => BettererResultsFile.Read(resultsPath));

        var context = new BettererRunContext(options.BaseDirectory);
        var runs = new List<BettererRunSummary>();
        foreach (var test in tests)
        {
            var run = await RunAsync(test, context, resultsPath, options).ConfigureAwait(false);
            options.Finished?.Invoke(run);
            runs.Add(run);
        }

        return runs;
    }

    private static async Task<BettererRunSummary> RunAsync(
        BettererTest test, BettererRunContext context, string resultsPath, BettererRunOptions options)
    {
        if (test.IsSkipped)
        {
            return new BettererRunSummary(test, BettererRunStatus.Skipped);
        }

        BettererResult result;
        try
        {
            result = MakeComparable(await test.MeasureAsync(context).ConfigureAwait(false), context);
        }
        catch (Exception error)
        {
            return BettererRunSummary.Failed(test, error);
        }

        // Other runs can use the same file. While this one compares and records, they wait. Otherwise, a slow test
        // could replace what a faster one has improved in the meantime.
        return BettererFileLock.Run(resultsPath, () =>
        {
            var results = BettererResultsFile.Read(resultsPath);
            var run = BettererJudge.Judge(test, result, results.GetValueOrDefault(test.Name), options);
            if (run.ShouldRecord && !options.IsReadOnly)
            {
                results[test.Name] = result;
                BettererResultsFile.Write(resultsPath, results);
            }

            return run;
        });
    }

    // Name the files the same way on every machine, and count an issue once that two projects report for a file they share.
    // If they do not agree how severe it is, the worse counts. A recorded result is not touched: after a merge, two
    // different issues can seem to be at the same place.
    private static BettererResult MakeComparable(BettererResult? result, BettererRunContext context) => result switch
    {
        null => throw new InvalidOperationException("It returned nothing."),
        BettererIssues issues => new BettererIssues(issues.All
            .Select(issue => issue.File is null ? issue : issue with { File = context.MakePortable(issue.File) })
            .OrderByDescending(issue => issue.Severity)
            .DistinctBy(issue => (issue.File, issue.Line, issue.Column, issue.Text))),
        _ => result,
    };
}
