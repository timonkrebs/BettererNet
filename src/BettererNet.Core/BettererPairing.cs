namespace BettererNet;

/// <summary>Finds the issues of a file that two results have in common, although they may have moved in between.</summary>
internal static class BettererPairing
{
    /// <summary>
    /// Pair the issues that say the same in the same column, then the remaining ones that say the same: re-indenting
    /// code changes the column, too. Where one side has more of them, those on the closest lines are paired. Both lists
    /// have to be in the order of the lines.
    /// </summary>
    /// <returns>For each issue of either side the index of its counterpart on the other one, or -1.</returns>
    public static (int[] ToRight, int[] ToLeft) Pair(IReadOnlyList<BettererIssue> left, IReadOnlyList<BettererIssue> right)
    {
        var toRight = Enumerable.Repeat(-1, left.Count).ToArray();
        var toLeft = Enumerable.Repeat(-1, right.Count).ToArray();
        PairBy(issue => (issue.Text, issue.Column));
        PairBy(issue => issue.Text);
        return (toRight, toLeft);

        void PairBy<TKey>(Func<BettererIssue, TKey> key)
        {
            var candidates = Unpaired(right, toLeft).ToLookup(index => key(right[index]));
            foreach (var indices in Unpaired(left, toRight).GroupBy(index => key(left[index])))
            {
                foreach (var (leftIndex, rightIndex) in PairClosest(left, [.. indices], right, [.. candidates[indices.Key]]))
                {
                    toRight[leftIndex] = rightIndex;
                    toLeft[rightIndex] = leftIndex;
                }
            }
        }

        static List<int> Unpaired(IReadOnlyList<BettererIssue> issues, int[] counterparts) =>
            [.. Enumerable.Range(0, issues.Count).Where(index => counterparts[index] < 0)];
    }

    // Each issue of the shorter list gets the closest one of the longer list that leaves enough for the rest. On a tie
    // that is the later one: a line removed above moves an issue up, an added one down.
    private static IEnumerable<(int Left, int Right)> PairClosest(
        IReadOnlyList<BettererIssue> left, List<int> leftIndices, IReadOnlyList<BettererIssue> right, List<int> rightIndices)
    {
        if (leftIndices.Count > rightIndices.Count)
        {
            return PairClosest(right, rightIndices, left, leftIndices).Select(pair => (pair.Right, pair.Left));
        }

        var pairs = new List<(int, int)>(leftIndices.Count);
        for (int i = 0, next = 0; i < leftIndices.Count; i++, next++)
        {
            while (rightIndices.Count - next > leftIndices.Count - i && DistanceTo(next + 1) <= DistanceTo(next))
            {
                next++;
            }

            pairs.Add((leftIndices[i], rightIndices[next]));

            int DistanceTo(int candidate) => Math.Abs(right[rightIndices[candidate]].Line - left[leftIndices[i]].Line);
        }

        return pairs;
    }
}
