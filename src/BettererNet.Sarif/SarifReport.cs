using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>One result of a SARIF report.</summary>
/// <param name="RuleId">The rule that reported it, if the tool names one.</param>
/// <param name="Level">The SARIF level: <c>error</c>, <c>warning</c>, <c>note</c> or <c>none</c>.</param>
/// <param name="File">The file it is about, or <c>null</c> if it concerns no particular one.</param>
/// <param name="Line">The line, starting at 1.</param>
/// <param name="Column">The column, starting at 1.</param>
/// <param name="Length">The length on that line, or 0 if unknown.</param>
/// <param name="Message">The rule and its message.</param>
internal sealed record SarifResult(string? RuleId, string Level, string? File, int Line, int Column, int Length, string Message);

/// <summary>Reads SARIF 2.x reports.</summary>
internal static class SarifReport
{
    /// <summary>
    /// All results that are not suppressed in the source. Absolute paths become relative to
    /// <paramref name="baseDirectory"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a SARIF 2.x report.</exception>
    public static IEnumerable<SarifResult> Read(string reportPath, string baseDirectory)
    {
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
            foreach (var result in results.OfType<JsonObject>().Where(result => !IsSuppressed(result)))
            {
                var ruleId = result["ruleId"]?.GetValue<string>();

                // SARIF omits `level` when it matches the default of the rule.
                var level = result["level"]?.GetValue<string>() ?? defaultLevels.GetValueOrDefault(ruleId ?? string.Empty, "warning");

                var physical = (result["locations"] as JsonArray)?
                    .OfType<JsonObject>().FirstOrDefault()?["physicalLocation"] as JsonObject;
                var uri = (physical?["artifactLocation"] as JsonObject)?["uri"]?.GetValue<string>();

                var region = physical?["region"] as JsonObject;
                // SARIF positions are 1-based; clamp so a missing/malformed region never yields line 0.
                var startLine = Math.Max(1, region?["startLine"]?.GetValue<int>() ?? 1);
                var startColumn = Math.Max(1, region?["startColumn"]?.GetValue<int>() ?? 1);
                var endColumn = region?["endColumn"]?.GetValue<int>();
                var length = endColumn is int end && end > startColumn ? end - startColumn : 0;

                var text = result["message"]?["text"]?.GetValue<string>() ?? string.Empty;

                yield return new SarifResult(
                    ruleId,
                    level,
                    string.IsNullOrEmpty(uri) ? null : NormalizePath(uri, baseDirectory),
                    startLine,
                    startColumn,
                    length,
                    string.IsNullOrEmpty(ruleId) ? text : $"{ruleId}: {text}");
            }
        }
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
        // to a local path; in relative ones, special characters can be escaped, too.
        var path = Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile ? parsed.LocalPath : Uri.UnescapeDataString(uri);
        return (Path.IsPathRooted(path) ? Path.GetRelativePath(baseDirectory, path) : path).Replace('\\', '/');
    }
}
