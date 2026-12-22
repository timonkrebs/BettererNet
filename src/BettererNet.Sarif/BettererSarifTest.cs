using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// Factory for tests backed by a SARIF report (the standard static-analysis output format, emitted
/// by Roslyn analyzers via <c>-warnaserror</c>/<c>--report</c>, .NET format, and many other tools).
/// Importing SARIF turns any analyzer's findings into a Betterer file test.
/// </summary>
public static class BettererSarifTest
{
    private static readonly HashSet<string> DefaultLevels = new(StringComparer.OrdinalIgnoreCase) { "warning", "error" };

    /// <summary>
    /// Create a test from a SARIF (2.1.0) report. Results are kept when their level is in
    /// <paramref name="levels"/> and they are not suppressed in the source.
    /// </summary>
    /// <param name="name">The key the result is stored under in the results file.</param>
    /// <param name="sarifReportPath">Path of the report.</param>
    /// <param name="levels">The levels to track. Defaults to <c>warning</c> and <c>error</c>.</param>
    /// <param name="goal">Optional predicate that marks the test complete once it holds (e.g. <see cref="BettererFileTest.NoIssues"/>).</param>
    /// <param name="deadline">Optional date after which the test fails until the goal is met.</param>
    /// <param name="baseDirectory">
    /// Absolute paths in the report are stored relative to this directory, so that the results file fits
    /// every machine. Defaults to the directory of the report.
    /// </param>
    public static BettererTest<BettererFileIssues> Create(
        string name,
        string sarifReportPath,
        ISet<string>? levels = null,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        string? baseDirectory = null)
    {
        var included = levels ?? DefaultLevels;
        var root = Path.GetFullPath(baseDirectory ?? Path.GetDirectoryName(Path.GetFullPath(sarifReportPath))!);
        return BettererFileTest.Create(
            name,
            () => Parse(sarifReportPath, included, root),
            goal,
            deadline,
            fingerprint: () => BettererFileFingerprint.Compute(new[] { sarifReportPath }));
    }

    private static BettererFileIssues Parse(string reportPath, ISet<string> levels, string baseDirectory)
    {
        var issues = new BettererFileIssues();
        var root = JsonNode.Parse(File.ReadAllText(reportPath)) as JsonObject;
        if (root?["runs"] is not JsonArray runs || root["version"]?.ToString().StartsWith("2.", StringComparison.Ordinal) != true)
        {
            // Reading on would find no issues and pass for a perfect result.
            throw new InvalidDataException(
                $"'{reportPath}' is not a SARIF 2.x report. The C# compiler writes SARIF 1.0 by default; " +
                "set <ErrorLog>report.sarif,version=2.1</ErrorLog> in the project.");
        }

        foreach (var run in runs.OfType<JsonObject>())
        {
            if (run["results"] is not JsonArray results)
            {
                continue;
            }

            var defaultLevels = ReadDefaultLevels(run);
            foreach (var result in results.OfType<JsonObject>())
            {
                // SARIF omits `level` when it matches the default of the rule.
                var ruleId = result["ruleId"]?.GetValue<string>();
                var level = result["level"]?.GetValue<string>() ?? defaultLevels.GetValueOrDefault(ruleId ?? string.Empty, "warning");
                if (!levels.Contains(level) || IsSuppressed(result))
                {
                    continue;
                }

                var physical = (result["locations"] as JsonArray)?
                    .OfType<JsonObject>().FirstOrDefault()?["physicalLocation"] as JsonObject;
                var uri = (physical?["artifactLocation"] as JsonObject)?["uri"]?.GetValue<string>();
                if (string.IsNullOrEmpty(uri))
                {
                    continue; // results without a file location can't be tracked per file
                }

                var region = physical?["region"] as JsonObject;
                // SARIF positions are 1-based; clamp so a missing/malformed region never yields line 0.
                var startLine = Math.Max(1, region?["startLine"]?.GetValue<int>() ?? 1);
                var startColumn = Math.Max(1, region?["startColumn"]?.GetValue<int>() ?? 1);
                var endColumn = region?["endColumn"]?.GetValue<int>();
                var length = endColumn is int end && end > startColumn ? end - startColumn : 0;

                var text = result["message"]?["text"]?.GetValue<string>() ?? string.Empty;
                var message = string.IsNullOrEmpty(ruleId) ? text : $"{ruleId}: {text}";

                issues.Add(NormalizePath(uri, baseDirectory), startLine, startColumn, length, message);
            }
        }

        return issues;
    }

    // The level each rule declares for results that do not state their own.
    private static Dictionary<string, string> ReadDefaultLevels(JsonObject run)
    {
        var tool = run["tool"] as JsonObject;
        var levels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var component in (tool?["extensions"] as JsonArray ?? []).Prepend(tool?["driver"]).OfType<JsonObject>())
        {
            foreach (var rule in (component["rules"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (rule["id"]?.GetValue<string>() is { } id && rule["defaultConfiguration"]?["level"]?.GetValue<string>() is { } level)
                {
                    levels.TryAdd(id, level);
                }
            }
        }

        return levels;
    }

    // Somebody decided to live with this result. A suppression without a status counts as accepted.
    private static bool IsSuppressed(JsonObject result) =>
        result["suppressions"] is JsonArray { Count: > 0 } suppressions
        && suppressions.All(suppression => suppression?["status"]?.GetValue<string>() is null or "accepted");

    private static string NormalizePath(string uri, string baseDirectory)
    {
        // SARIF artifactLocation.uri is a URI, often emitted as file:///abs/path. Convert file URIs
        // to a local path; leave relative URIs as-is.
        var path = Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile ? parsed.LocalPath : uri;
        return (Path.IsPathRooted(path) ? Path.GetRelativePath(baseDirectory, path) : path).Replace('\\', '/');
    }
}
