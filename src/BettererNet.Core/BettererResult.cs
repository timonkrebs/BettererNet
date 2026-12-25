using System.Globalization;

namespace BettererNet;

/// <summary>What a test measured: <see cref="BettererIssues"/> or a <see cref="BettererNumber"/>.</summary>
public abstract class BettererResult
{
    private protected BettererResult()
    {
    }

    /// <summary>The number itself, or how many issues there are.</summary>
    internal abstract double Size { get; }
}

/// <summary>A number, such as the size of a file or the percentage of covered lines.</summary>
/// <param name="value">The number.</param>
/// <exception cref="ArgumentException">The value is no finite number, for example after a division by zero.</exception>
public sealed class BettererNumber(double value) : BettererResult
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
/// <param name="issues">What a test found. If it finds the same issue at the same place several times, that counts once.</param>
public sealed class BettererIssues(IEnumerable<BettererIssue> issues) : BettererResult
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

    /// <summary>
    /// The issues that <paramref name="baseline"/> does not have. An issue can move within its file. Of several equal ones
    /// in a file, those on the closest lines are taken for the known ones.
    /// </summary>
    internal IReadOnlyList<BettererIssue> NewSince(BettererIssues? baseline)
    {
        if (baseline is null)
        {
            return All;
        }

        var known = baseline.All.ToLookup(issue => issue.File, StringComparer.Ordinal);
        return
        [
            .. All.GroupBy(issue => issue.File, StringComparer.Ordinal).SelectMany(file =>
            {
                var current = file.ToList();
                var (_, toKnown) = BettererPairing.Pair([.. known[file.Key]], current);
                return current.Where((_, index) => toKnown[index] < 0);
            }),
        ];
    }
}
