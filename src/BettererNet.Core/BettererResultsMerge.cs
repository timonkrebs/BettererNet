using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// Merge of two results files for resolving git conflicts in <c>.betterer.results</c>. Produces the
/// tightest baseline that preserves both sides' improvements. A test present on only one side is
/// carried over, and what only one side changed since the common base is taken from that side.
/// Otherwise the fixed and the added items of both sides are applied to lists (issues are matched by
/// hash, so a moved line is no change), and of two numbers the one further from the base is kept, or
/// the base itself if they moved in opposite directions.
/// </summary>
/// <remarks>
/// Without a base, lists take their intersection and numbers the minimum. The minimum is the weaker
/// value for a test where bigger is better, so pass the base whenever there is one.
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
        var countsA = a.CountBy(Identity).ToDictionary();
        var countsB = b.CountBy(Identity).ToDictionary();
        var countsBase = origin?.CountBy(Identity).ToDictionary();

        var result = new JsonArray();
        foreach (var items in a.Concat(b).GroupBy(Identity))
        {
            var (countA, countB) = (countsA.GetValueOrDefault(items.Key), countsB.GetValueOrDefault(items.Key));

            // Relative to the base, the fixes and additions of both sides add up. Without a base, an item
            // that one side lacks counts as fixed there.
            var count = countsBase is null ? Math.Min(countA, countB) : countA + countB - countsBase.GetValueOrDefault(items.Key);
            if (!IsIssue(items.First()))
            {
                // Two equal issues are two places in the code, but two equal plain values are one and the same.
                count = Math.Min(count, Math.Max(countA, countB));
            }

            foreach (var item in items.Take(count))
            {
                result.Add(item?.DeepClone());
            }
        }

        return result;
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

    // Issues are recognized by their hash, which leaves out the line; any other item by its whole value.
    private static string Identity(JsonNode? item) => IsIssue(item) ? item!["hash"]!.ToJsonString() : item?.ToJsonString() ?? "null";

    private static bool IsIssue(JsonNode? item) => item is JsonObject issue && issue["hash"] is not null;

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
