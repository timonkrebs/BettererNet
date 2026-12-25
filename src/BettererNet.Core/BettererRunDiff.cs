using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>Computes the new file-test issues a run introduced versus its baseline, with file paths.</summary>
internal static class BettererRunDiff
{
    public static IReadOnlyList<(string File, BettererFileIssue Issue)> NewIssues(BettererRunSummary run)
    {
        // Only file tests carry per-issue detail (a JSON object of file -> issues).
        if (run.Result is not JsonObject)
        {
            return [];
        }

        var current = BettererFileIssuesSerializer.Instance.Deserialize(run.Result);
        var baseline = run.Baseline is JsonObject
            ? BettererFileIssuesSerializer.Instance.Deserialize(run.Baseline)
            : new BettererFileIssues();

        // The diff returns the very instances of `current`, which know their file there.
        var added = BettererFileIssues.Diff(baseline, current).New.ToHashSet(ReferenceEqualityComparer.Instance);
        return current.Files
            .SelectMany(file => file.Value.Where(added.Contains).Select(issue => (file.Key, issue)))
            .ToList();
    }

    /// <summary>The new issues or names, one line each.</summary>
    public static IReadOnlyList<string> Describe(BettererRunSummary run) =>
        run.Result is JsonArray names
            ? [.. names.Select(ToText).Except((run.Baseline as JsonArray ?? []).Select(ToText))]
            : [.. NewIssues(run).Select(item => $"{item.File}:{item.Issue.Line}:{item.Issue.Column} {item.Issue.Message}")];

    private static string ToText(JsonNode? item) => item?.ToString() ?? string.Empty;
}
