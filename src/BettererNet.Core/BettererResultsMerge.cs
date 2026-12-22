using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// Merge of two results files for resolving git conflicts in <c>.betterer.results</c>. Produces the
/// tightest baseline that preserves both sides' improvements. A test present on only one side is
/// carried over, and what only one side changed since the common base is taken from that side.
/// Otherwise the fixed and the added items of both sides are applied to lists (issues are recognized
/// as in <see cref="BettererFileIssues.Diff"/>, so moving one is no change), and of two numbers the one
/// further from the base is kept, or the base itself if they moved in opposite directions.
/// </summary>
/// <remarks>
/// <para>
/// Without a base, lists take their intersection and numbers the minimum. The minimum is the weaker
/// value for a test where bigger is better, so pass the base whenever there is one.
/// </para>
/// <para>
/// The file does not tell which of several equal issues a side fixed. The closest line decides, which can
/// be wrong after large edits; the next run then finds one issue too many or too few in the baseline.
/// </para>
/// </remarks>
public static class BettererResultsMerge
{
    /// <summary>Merge the per-test results of two files, returning the merged (canonical) values.</summary>
    /// <param name="ours">One version of the results.</param>
    /// <param name="theirs">The other version of the results.</param>
    /// <param name="base">The common ancestor of both, if there is one.</param>
    public static IReadOnlyDictionary<string, JsonNode> Merge(BettererResultsFile ours, BettererResultsFile theirs, BettererResultsFile? @base = null)
    {
        var merged = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);

        foreach (var name in ours.Results.Keys.Union(theirs.Results.Keys, StringComparer.Ordinal))
        {
            var hasOurs = ours.Results.TryGetValue(name, out var a);
            var hasTheirs = theirs.Results.TryGetValue(name, out var b);

            JsonNode? origin = null;
            if (@base is not null && !@base.Results.TryGetValue(name, out origin))
            {
                // Added on both sides, each starting from nothing.
                origin = a is JsonArray ? new JsonArray() : new JsonObject();
            }

            var value = hasOurs && hasTheirs ? MergeValue(a, b, origin)
                : hasOurs ? a
                : b;

            if (JsonCanonicalizer.Canonicalize(value) is { } canonical)
            {
                merged[name] = canonical;
            }
        }

        return merged;
    }

    /// <summary>Merge two results files on disk and write the result to <paramref name="outputPath"/>.</summary>
    public static Task MergeFilesAsync(string oursPath, string theirsPath, string outputPath, CancellationToken cancellationToken = default) =>
        MergeFilesAsync(oursPath, theirsPath, outputPath, basePath: null, cancellationToken);

    /// <summary>
    /// Merge two results files on disk, given their common ancestor, and write the result to
    /// <paramref name="outputPath"/>.
    /// </summary>
    public static async Task MergeFilesAsync(string oursPath, string theirsPath, string outputPath, string? basePath, CancellationToken cancellationToken = default)
    {
        var ours = await BettererResultsFile.LoadAsync(oursPath, cancellationToken).ConfigureAwait(false);
        var theirs = await BettererResultsFile.LoadAsync(theirsPath, cancellationToken).ConfigureAwait(false);
        var @base = basePath is null ? null : await BettererResultsFile.LoadAsync(basePath, cancellationToken).ConfigureAwait(false);

        var merged = Merge(ours, theirs, @base);
        var output = BettererResultsFile.Create(outputPath);
        foreach (var (name, value) in merged)
        {
            output.Set(name, value);
        }

        await output.SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    // `origin` is the value in the common base, or null if that is unknown.
    private static JsonNode? MergeValue(JsonNode? a, JsonNode? b, JsonNode? origin)
    {
        if (JsonCanonicalizer.AreEqual(a, b) || (origin is not null && JsonCanonicalizer.AreEqual(b, origin)))
        {
            return a?.DeepClone();
        }

        if (origin is not null && JsonCanonicalizer.AreEqual(a, origin))
        {
            return b?.DeepClone();
        }

        if (TryGetNumber(a, out var numberA) && TryGetNumber(b, out var numberB))
        {
            // The file does not say whether smaller or bigger is better. If both sides moved the same way from
            // the base, the one that went further is right in either case.
            var (smaller, bigger) = numberA < numberB ? (a, b) : (b, a);
            var merged = !TryGetNumber(origin, out var numberBase) || Math.Max(numberA, numberB) < numberBase ? smaller
                : Math.Min(numberA, numberB) > numberBase ? bigger
                : origin;
            return merged!.DeepClone();
        }

        if (a is JsonArray arrayA && b is JsonArray arrayB)
        {
            return MergeArrays(arrayA, arrayB, origin as JsonArray);
        }

        if (a is JsonObject objectA && b is JsonObject objectB)
        {
            return MergeObjects(objectA, objectB, origin as JsonObject);
        }

        // Incompatible shapes: keep the tighter (fewer items).
        return CountItems(a) <= CountItems(b) ? a?.DeepClone() : b?.DeepClone();
    }

    private static JsonArray MergeArrays(JsonArray a, JsonArray b, JsonArray? origin)
    {
        IEnumerable<JsonNode?> merged;
        if (origin is null)
        {
            // An item that one side lacks counts as fixed there.
            var (toB, _) = Pair(a, b);
            merged = a.Where((_, i) => toB[i] >= 0);
        }
        else
        {
            var (toA, fromA) = Pair(origin, a);
            var (toB, fromB) = Pair(origin, b);

            // Keep what neither side fixed, in the version that changed, and add what either side added. What
            // both added on the same line comes from the same change and counts once.
            var kept = origin.Zip(toA, toB)
                .Where(item => item is { Second: >= 0, Third: >= 0 })
                .Select(item => Text(a[item.Second]) == Text(item.First) ? b[item.Third] : a[item.Second]);
            var addedByA = a.Where((_, i) => fromA[i] < 0).ToList();
            var addedByB = b.Where((_, i) => fromB[i] < 0).ToList();
            var (_, same) = BettererPairing.Pair(addedByA, addedByB, _ => 0, Text);
            merged = kept.Concat(addedByA).Concat(addedByB.Where((_, i) => same[i] < 0));
        }

        return new JsonArray(merged.Select(item => item?.DeepClone()).ToArray());
    }

    private static JsonObject MergeObjects(JsonObject a, JsonObject b, JsonObject? origin)
    {
        // A file without issues is not listed, so a missing key stands for an empty list.
        static JsonNode? ValueOf(JsonObject node, string key) => node.TryGetPropertyValue(key, out var value) ? value : new JsonArray();

        var result = new JsonObject();
        foreach (var key in a.Concat(b).Select(pair => pair.Key).Distinct())
        {
            var (valueA, valueB) = (ValueOf(a, key), ValueOf(b, key));
            var merged = MergeValue(valueA, valueB, origin is null ? null : ValueOf(origin, key));

            // Drop a file when its last issue is gone, but keep an empty list that belongs to a custom result.
            var isFile = !a.ContainsKey(key) || !b.ContainsKey(key) || (valueA is JsonArray { Count: > 0 } items && IsIssue(items[0]));
            if (!isFile || merged is not JsonArray { Count: 0 })
            {
                result[key] = merged;
            }
        }

        return result;
    }

    // Issues are recognized as in BettererFileIssues.Diff, any other item by its whole value.
    private static (int[] ToRight, int[] ToLeft) Pair(JsonArray left, JsonArray right) => BettererPairing.Pair(
        left,
        right,
        item => IsIssue(item) && TryGetNumber(item!["line"], out var line) ? (int)line : 0,
        item => Text(IsIssue(item) ? item!["hash"] : item),
        item => Text(IsIssue(item) ? item!["message"] : item));

    private static bool IsIssue(JsonNode? item) => item is JsonObject issue && issue["hash"] is not null && issue["message"] is not null;

    private static string Text(JsonNode? node) => node?.ToJsonString() ?? "null";

    private static bool TryGetNumber(JsonNode? node, out double value)
    {
        value = 0;
        return node is JsonValue jsonValue && jsonValue.TryGetValue(out value);
    }

    private static int CountItems(JsonNode? node) => node switch
    {
        JsonArray array => array.Count,
        JsonObject obj => obj.Sum(pair => CountItems(pair.Value)),
        null => 0,
        _ => 1,
    };
}
