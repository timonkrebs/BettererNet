using System.Text.Json.Nodes;

namespace BettererNet.Cli;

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
}
