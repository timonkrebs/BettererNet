namespace BettererNet;

/// <summary>How a run with several tests ended.</summary>
/// <param name="Runs">How each test ended.</param>
/// <param name="StartCommand">The command that records progress.</param>
internal sealed record BettererSuiteSummary(IReadOnlyList<BettererRunSummary> Runs, string StartCommand)
{
    private const int MaxNamesShown = 10;

    /// <summary>The names in the results file that belong to no test.</summary>
    public IReadOnlyList<string> Orphans { get; init; } = [];

    /// <summary>Whether the run removed the results of the <see cref="Orphans"/>.</summary>
    public bool RemovedOrphans { get; init; }

    public bool IsFailure => Runs.Any(run => run.IsFailure || run.IsOutOfDate);

    /// <summary>
    /// What to do about progress that is not in the results file, or <c>null</c> if all of it is. It fails a run that may not
    /// record it, although no test failed.
    /// </summary>
    /// <param name="escape">Escapes the name of a test, if the report needs that.</param>
    public string? GetOutOfDateMessage(Func<string, string>? escape = null)
    {
        var names = Runs.Where(run => run.IsOutOfDate).Select(run => run.Test.Name).ToList();
        return names.Count == 0 ? null
            : $"The results file is out of date for {names.Count} test(s): {List(names, escape)}. " +
                $"Run `{StartCommand}` and commit the updated results file.";
    }

    /// <summary>
    /// What to do about the <see cref="Orphans"/>, or that they are gone. A run that fails only says the latter, because
    /// <c>--update</c> would also accept what got worse.
    /// </summary>
    /// <param name="escape">Escapes the name of a test, if the report needs that.</param>
    public string? GetOrphansMessage(Func<string, string>? escape = null) =>
        Orphans.Count == 0 ? null
        : RemovedOrphans ? $"Removed the results of {Orphans.Count} test(s) that do not exist any more: {List(Orphans, escape)}."
        : IsFailure ? null
        : $"The results file has results of {Orphans.Count} test(s) that do not exist any more: {List(Orphans, escape)}. " +
            $"If you do not need them, run `{StartCommand} --update` to remove them.";

    private static string List(IReadOnlyCollection<string> names, Func<string, string>? escape)
    {
        var shown = names.Take(MaxNamesShown).Select(name => escape?.Invoke(name) ?? name);
        var more = names.Count > MaxNamesShown ? $", and {names.Count - MaxNamesShown} more" : string.Empty;
        return $"{string.Join(", ", shown)}{more}";
    }
}
