using System.Globalization;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>
/// The numbers in the message of an analyzer: what it measured, a limit, or the line of other code. They can change while the
/// issue stays the same.
/// </summary>
internal static partial class BettererMessageNumbers
{
    // This is no character, so no message has it. A # can be in a text that the message quotes.
    private const string Placeholder = "\uFFFF";

    /// <summary>What an issue says, with a placeholder for each number in its message.</summary>
    public static string Hide(BettererIssue issue) => (issue with { Message = Number().Replace(HidePositions(issue), Placeholder) }).Text;

    /// <summary>Compare the numbers of two issues that say the same without them.</summary>
    /// <returns>Less than 0 if some got better and none worse, 0 if at most the line of other code changed, and more than 0 otherwise.</returns>
    public static int Compare(BettererIssue before, BettererIssue now)
    {
        var (known, current) = (Read(before), Read(now));

        // The last number is often a limit, as in "from 14 to the 10 allowed". If no other one is above it, more is better, as
        // for the maintainability index of CA1505.
        var limit = current.LastOrDefault();
        var moreIsBetter = known.LastOrDefault() == limit && known.Concat(current).All(number => number <= limit);
        var changes = known.Zip(current, (a, b) => moreIsBetter ? a.CompareTo(b) : b.CompareTo(a)).ToList();
        return changes.Exists(change => change > 0) ? 1 : changes.Sum();
    }

    private static List<double> Read(BettererIssue issue) =>
        [.. Number().Matches(HidePositions(issue)).Select(number => double.Parse(number.Value, CultureInfo.InvariantCulture))];

    private static string HidePositions(BettererIssue issue) => Position().Replace(issue.Message, Placeholder);

    // Other code moves whenever somebody adds a line above it, as in "This branch duplicates the one on line 7."
    [GeneratedRegex(@"(?<=\b(line|column) )[0-9]+", RegexOptions.IgnoreCase)]
    private static partial Regex Position();

    // Such as 14, 1,200 or 79.5, but not a part of a name or a version, such as Order2 or 10.0.1.
    [GeneratedRegex(@"(?<![\w.])[0-9]+(,[0-9]{3})*(\.[0-9]+)?(?!\w|\.\w)")]
    private static partial Regex Number();
}
