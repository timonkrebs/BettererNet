namespace BettererNet;

/// <summary>Finds the items two lists have in common, for issues that may have moved in between.</summary>
internal static class BettererPairing
{
    /// <summary>
    /// Pair the items of two lists that agree on the first key, then the remaining ones on the next key. Where
    /// one list has more items with the same key than the other, those on the closest lines are paired.
    /// </summary>
    /// <returns>For each item of either list the index of its counterpart in the other one, or -1.</returns>
    public static (int[] ToRight, int[] ToLeft) Pair<T>(IList<T> left, IList<T> right, Func<T, int> line, params Func<T, string>[] keys)
    {
        var toRight = Enumerable.Repeat(-1, left.Count).ToArray();
        var toLeft = Enumerable.Repeat(-1, right.Count).ToArray();

        foreach (var key in keys)
        {
            var candidates = Unpaired(right, toLeft).ToLookup(item => key(right[item.Index]));
            foreach (var items in Unpaired(left, toRight).GroupBy(item => key(left[item.Index])))
            {
                foreach (var (leftIndex, rightIndex) in PairClosest(items.ToList(), candidates[items.Key].ToList()))
                {
                    toRight[leftIndex] = rightIndex;
                    toLeft[rightIndex] = leftIndex;
                }
            }
        }

        return (toRight, toLeft);

        List<(int Index, int Line)> Unpaired(IList<T> items, int[] counterparts) =>
            items.Select((item, index) => (Index: index, Line: line(item)))
                .Where(item => counterparts[item.Index] < 0)
                .OrderBy(item => item.Line)
                .ToList();
    }

    // Both lists are in line order. Each item of the shorter one gets the closest item of the longer one that leaves
    // enough for the rest. On a tie that is the later one: a line removed above moves an issue up, an added one down.
    private static IEnumerable<(int Left, int Right)> PairClosest(List<(int Index, int Line)> left, List<(int Index, int Line)> right)
    {
        if (left.Count > right.Count)
        {
            return PairClosest(right, left).Select(pair => (pair.Right, pair.Left));
        }

        var pairs = new List<(int, int)>(left.Count);
        for (int i = 0, next = 0; i < left.Count; i++, next++)
        {
            while (right.Count - next > left.Count - i
                && Math.Abs(right[next + 1].Line - left[i].Line) <= Math.Abs(right[next].Line - left[i].Line))
            {
                next++;
            }

            pairs.Add((left[i].Index, right[next].Index));
        }

        return pairs;
    }
}
