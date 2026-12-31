using System.Globalization;

namespace BettererNet;

/// <summary>What a test measured: <see cref="BettererIssues"/> or a <see cref="BettererNumber"/>.</summary>
internal abstract class BettererResult
{
    /// <summary>The number itself, or how many issues there are.</summary>
    internal abstract double Size { get; }
}

/// <summary>A number, such as the size of a file or the percentage of covered lines.</summary>
/// <param name="value">The number.</param>
/// <exception cref="ArgumentException">The value is no finite number, for example after a division by zero.</exception>
internal sealed class BettererNumber(double value) : BettererResult
{
    /// <summary>The number.</summary>
    public double Value { get; } = double.IsFinite(value)
        ? value
        : throw new ArgumentException($"{value.ToString(CultureInfo.InvariantCulture)} cannot be compared with other numbers.");

    internal override double Size => Value;

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A list of issues, such as warnings, or the names of types that break a rule.</summary>
/// <param name="issues">What a test found.</param>
internal sealed class BettererIssues(IEnumerable<BettererIssue> issues) : BettererResult
{
    /// <summary>The issues, sorted by file and position.</summary>
    public IReadOnlyList<BettererIssue> All { get; } =
    [
        .. issues
            .OrderBy(issue => issue.File, StringComparer.Ordinal)
            .ThenBy(issue => issue.Line)
            .ThenBy(issue => issue.Column)
            .ThenBy(issue => issue.Text, StringComparer.Ordinal),
    ];

    internal override double Size => All.Count;

    /// <inheritdoc />
    public override string ToString() => $"{All.Count} issue(s)";

    /// <summary>The same issues, in files that have other names now.</summary>
    /// <param name="files">The new names by the old ones.</param>
    internal BettererIssues Rename(IReadOnlyDictionary<string, string> files) =>
        new(All.Select(issue => issue.File is not null && files.TryGetValue(issue.File, out var name) ? issue with { File = name } : issue));

    /// <summary>
    /// The issues that <paramref name="baseline"/> does not have, and whether a number in the message of another one got
    /// better. An issue can move within its file. Of several equal ones in a file, those on the closest lines are taken for
    /// the known ones.
    /// </summary>
    internal (IReadOnlyList<BettererIssue> New, bool HasBetterNumbers) ChangesSince(BettererIssues? baseline)
    {
        // After somebody changed only upper and lower case, a folder can keep its old name on some Windows machines.
        var files = (baseline?.All ?? []).ToLookup(issue => issue.File, StringComparer.OrdinalIgnoreCase);
        var issues = All.GroupBy(issue => issue.File, StringComparer.OrdinalIgnoreCase).SelectMany(file =>
        {
            var (before, now) = (files[file.Key].ToList(), file.ToList());
            var (_, toBefore) = BettererPairing.Pair(before, now);
            return now.Select((issue, index) => (Issue: issue, Known: before.ElementAtOrDefault(toBefore[index])));
        }).ToList();
        return (
            [.. issues.Where(issue => issue.Known is null).Select(issue => issue.Issue)],
            issues.Exists(issue => issue.Known is not null && BettererMessageNumbers.Compare(issue.Known, issue.Issue) < 0));
    }
}
