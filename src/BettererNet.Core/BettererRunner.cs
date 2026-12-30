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
            result = NameFilesPortably(await test.MeasureAsync(context).ConfigureAwait(false), context);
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
            var recorded = results.GetValueOrDefault(test.Name);
            var baseline = FollowRenames(recorded, result, context);
            var run = BettererJudge.Judge(test, result, baseline, options);

            // Another file can get an old name later, so the new ones are recorded, too, unless something got worse. A
            // read-only run does not ask for that.
            var hasNewNames = baseline != recorded && run is { NewIssues.Count: 0, IsOverBudget: false };
            if ((run.ShouldRecord || hasNewNames) && !options.IsReadOnly)
            {
                results[test.Name] = result;
                BettererResultsFile.Write(resultsPath, results);
            }

            return run;
        });
    }

    // The recorded result, with the names that its files have now.
    private static BettererResult? FollowRenames(BettererResult? recorded, BettererResult result, BettererRunContext context) =>
        (recorded, result) is (BettererIssues before, BettererIssues now)
        && BettererRenames.Find(before, now, file => File.Exists(Path.Combine(context.BaseDirectory, file))) is { Count: > 0 } renames
            ? before.Rename(renames)
            : recorded;

    private static BettererResult NameFilesPortably(BettererResult result, BettererRunContext context) => result is BettererIssues issues
        ? new BettererIssues(issues.All.Select(issue => issue.File is null ? issue : issue with { File = context.MakePortable(issue.File) }))
        : result;
}
