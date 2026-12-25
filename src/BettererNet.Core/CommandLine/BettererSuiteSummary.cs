namespace BettererNet;

/// <summary>How a run with several tests ended.</summary>
/// <param name="Runs">How each test ended.</param>
/// <param name="StartCommand">The command that records progress.</param>
internal sealed record BettererSuiteSummary(IReadOnlyList<BettererRunSummary> Runs, string StartCommand)
{
    private const int MaxNamesShown = 10;

    public bool IsFailure => Runs.Any(run => run.IsFailure || run.IsOutOfDate);

    /// <summary>
    /// What to do about progress that is not in the results file, or <c>null</c> if all of it is. It fails a run that may not
    /// record it, although no test failed.
    /// </summary>
    /// <param name="escape">Escapes the name of a test, if the report needs that.</param>
    public string? GetOutOfDateMessage(Func<string, string>? escape = null)
    {
        var names = Runs.Where(run => run.IsOutOfDate).Select(run => escape?.Invoke(run.Test.Name) ?? run.Test.Name).ToList();
        var more = names.Count > MaxNamesShown ? $", and {names.Count - MaxNamesShown} more" : string.Empty;
        return names.Count == 0 ? null
            : $"The results file is out of date for {names.Count} test(s): {string.Join(", ", names.Take(MaxNamesShown))}{more}. " +
                $"Run `{StartCommand}` and commit the updated results file.";
    }
}
