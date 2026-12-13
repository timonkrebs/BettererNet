namespace BettererNet.Cli;

/// <summary>
/// The wording the reporters share when a read-only run finds the results file out of date
/// (see <see cref="BettererSuiteSummary.OutOfDateTests"/>).
/// </summary>
internal static class BettererOutOfDateMessage
{
    private const int MaxNamesShown = 10;

    /// <summary>What to do about it.</summary>
    public const string Hint = "Run `betterernet start` and commit the updated results file.";

    /// <summary>One sentence naming the tests whose recorded result no longer matches.</summary>
    public static string Describe(BettererSuiteSummary suite)
    {
        var names = suite.OutOfDateTests;
        var shown = string.Join(", ", names.Take(MaxNamesShown));
        var more = names.Count > MaxNamesShown ? $", and {names.Count - MaxNamesShown} more" : string.Empty;
        return $"The results file is out of date for {names.Count} test(s): {shown}{more}.";
    }
}
