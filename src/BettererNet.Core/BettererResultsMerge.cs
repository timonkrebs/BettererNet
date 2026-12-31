namespace BettererNet;

/// <summary>
/// Merges the results of two branches, so that neither loses what it fixed: what one of them fixed is gone, and what
/// one of them added stays.
/// </summary>
/// <remarks>
/// The results do not tell which of several equal issues in a file a branch fixed. The closest line decides, which can be
/// wrong. The next run then finds an issue too many or too few in the baseline.
/// </remarks>
internal static class BettererResultsMerge
{
    /// <summary>Merge the results of two branches.</summary>
    /// <param name="ours">The results of one branch.</param>
    /// <param name="theirs">The results of the other branch.</param>
    /// <param name="base">
    /// The results both branches started from. Without them, nobody knows whether an issue that only one branch has was
    /// added there or fixed on the other one. It counts as fixed then, and the smaller number wins.
    /// </param>
    public static SortedDictionary<string, BettererResult> Merge(
        IReadOnlyDictionary<string, BettererResult> ours,
        IReadOnlyDictionary<string, BettererResult> theirs,
        IReadOnlyDictionary<string, BettererResult>? @base = null)
    {
        var merged = new SortedDictionary<string, BettererResult>(StringComparer.Ordinal);
        foreach (var name in ours.Keys.Union(theirs.Keys, StringComparer.Ordinal))
        {
            var (a, b, origin) = (ours.GetValueOrDefault(name), theirs.GetValueOrDefault(name), @base?.GetValueOrDefault(name));
            var result = @base is not null && AreEqual(b, origin) ? a // only the first branch changed or removed it
                : @base is not null && AreEqual(a, origin) ? b
                : a is null || b is null ? a ?? b
                : Merge(a, b, origin ?? (@base is null ? null : new BettererIssues([])));
            if (result is not null)
            {
                merged[name] = result;
            }
        }

        return merged;
    }

    private static BettererResult Merge(BettererResult ours, BettererResult theirs, BettererResult? origin) => (ours, theirs) switch
    {
        (BettererNumber a, BettererNumber b) => MergeNumbers(a, b, origin as BettererNumber),
        (BettererIssues a, BettererIssues b) => MergeIssues(a, b, origin as BettererIssues),
        _ => ours, // The test is another one now. Its next run says so.
    };

    // The results do not tell whether a smaller or a bigger number is better. If both branches moved it the same way, the
    // one that went further is right in either case.
    private static BettererNumber MergeNumbers(BettererNumber ours, BettererNumber theirs, BettererNumber? origin)
    {
        var (smaller, bigger) = ours.Value < theirs.Value ? (ours, theirs) : (theirs, ours);
        return origin is null || bigger.Value < origin.Value ? smaller
            : smaller.Value > origin.Value ? bigger
            : origin;
    }

    private static BettererIssues MergeIssues(BettererIssues ours, BettererIssues theirs, BettererIssues? origin)
    {
        if (origin is null)
        {
            return MergeFiles(ours, theirs, null);
        }

        // One branch can have fixed something in a file that the other one renamed, so the files are compared by their old
        // names. If both branches renamed a file, it gets the name in ours.
        var (byUs, byThem) = (BettererRenames.Find(origin, ours), BettererRenames.Find(origin, theirs));
        return MergeFiles(ours.Rename(Reverse(byUs)), theirs.Rename(Reverse(byThem)), origin).Rename(byUs).Rename(byThem);

        static Dictionary<string, string> Reverse(IReadOnlyDictionary<string, string> renames) =>
            renames.ToDictionary(rename => rename.Value, rename => rename.Key, StringComparer.OrdinalIgnoreCase);
    }

    private static BettererIssues MergeFiles(BettererIssues ours, BettererIssues theirs, BettererIssues? origin)
    {
        var (a, b, o) = (ByFile(ours), ByFile(theirs), ByFile(origin));
        return new BettererIssues(
            from file in ours.All.Concat(theirs.All).Select(issue => issue.File).Distinct(StringComparer.OrdinalIgnoreCase)
            from issue in MergeFile([.. a[file]], [.. b[file]], origin is null ? null : [.. o[file]])
            select issue with { File = file });

        static ILookup<string?, BettererIssue> ByFile(BettererIssues? issues) =>
            (issues?.All ?? []).ToLookup(issue => issue.File, StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<BettererIssue> MergeFile(List<BettererIssue> ours, List<BettererIssue> theirs, List<BettererIssue>? origin)
    {
        if (origin is null)
        {
            var (counterparts, _) = BettererPairing.Pair(ours, theirs, rightIsNewer: false);
            return Enumerable.Range(0, ours.Count)
                .Where(index => counterparts[index] >= 0)
                .Select(index => TakeBetter(ours[index], theirs[counterparts[index]]));
        }

        var (toOurs, fromOurs) = BettererPairing.Pair(origin, ours);
        var (toTheirs, fromTheirs) = BettererPairing.Pair(origin, theirs);

        // What neither branch fixed, from the branch that improved a number in the message, or else from the one that moved it.
        var kept = Enumerable.Range(0, origin.Count)
            .Where(index => toOurs[index] >= 0 && toTheirs[index] >= 0)
            .Select(index => (Origin: origin[index], Ours: ours[toOurs[index]], Theirs: theirs[toTheirs[index]]))
            .Select(issue => Place(issue.Ours) == Place(issue.Origin) ? issue.Theirs : TakeBetter(issue.Ours, issue.Theirs));

        // What both added at the same place comes from the same change and counts once.
        var added = ours.Where((_, index) => fromOurs[index] < 0).ToList();
        var known = added.ConvertAll(Place);
        return kept.Concat(added).Concat(theirs.Where((issue, index) => fromTheirs[index] < 0 && !known.Remove(Place(issue))));

        static BettererIssue TakeBetter(BettererIssue our, BettererIssue their) => BettererMessageNumbers.Compare(our, their) < 0 ? their : our;
    }

    private static bool AreEqual(BettererResult? left, BettererResult? right) =>
        (left, right) is (BettererIssues a, BettererIssues b)
            ? a.All.Select(issue => (issue.File, Place(issue))).SequenceEqual(b.All.Select(issue => (issue.File, Place(issue))))
            : left?.ToString() == right?.ToString();

    // The text and not the issue itself, because an older version of the file can have the rule in the message.
    private static (int, int, string) Place(BettererIssue issue) => (issue.Line, issue.Column, issue.Text);
}
