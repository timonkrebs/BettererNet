namespace BettererNet;

/// <summary>Finds the issues of a file that two results have in common, although they may have moved in between.</summary>
internal static class BettererPairing
{
    /// <summary>
    /// Pair the issues that say the same in the same column, then the remaining ones that say the same: re-indenting
    /// code changes the column, too. Where one side has more of them, those on the closest lines are paired. Both lists
    /// have to be in the order of the lines. Last come the issues of a rule that only differ in the numbers in their messages.
    /// </summary>
    /// <param name="left">The issues of one side.</param>
    /// <param name="right">The issues of the other side.</param>
    /// <param name="rightIsNewer">Whether an issue on the right side is another one if a number in its message is worse.</param>
    /// <returns>For each issue of either side the index of its counterpart on the other one, or -1.</returns>
    public static (int[] ToRight, int[] ToLeft) Pair(IReadOnlyList<BettererIssue> left, IReadOnlyList<BettererIssue> right, bool rightIsNewer = true)
    {
        var toRight = Enumerable.Repeat(-1, left.Count).ToArray();
        var toLeft = Enumerable.Repeat(-1, right.Count).ToArray();
        PairBy(issue => (issue.Text, issue.Column));
        PairBy(issue => issue.Text);
        PairBy(BettererMessageNumbers.Hide);
        return (toRight, toLeft);

        void PairBy<TKey>(Func<BettererIssue, TKey> key)
        {
            var candidates = Unpaired(right, toLeft).ToLookup(index => key(right[index]));
            foreach (var indices in Unpaired(left, toRight).GroupBy(index => key(left[index])))
            {
                foreach (var (leftIndex, rightIndex) in PairClosest(left, [.. indices], right, [.. candidates[indices.Key]]))
                {
                    if (AreSame(left[leftIndex], right[rightIndex]))
                    {
                        toRight[leftIndex] = rightIndex;
                        toLeft[rightIndex] = leftIndex;
                    }
                }
            }
        }

        // Without a rule, the text can be anything, such as the code that a pattern matches.
        bool AreSame(BettererIssue before, BettererIssue now) =>
            before.Text == now.Text || (now.Rule is not null && (!rightIsNewer || BettererMessageNumbers.Compare(before, now) <= 0));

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
