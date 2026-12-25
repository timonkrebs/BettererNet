using System.Globalization;
using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>Reads SARIF 2.x reports.</summary>
internal static class SarifReport
{
    /// <summary>
    /// All results that are not suppressed in the source, with the paths of the report. Each comes with the place where it
    /// ends, because several can start at the same one: in <c>a.B.C</c>, both <c>a</c> and <c>a.B</c> can be null.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a SARIF 2.x report, or the tool that wrote it failed.</exception>
    public static IEnumerable<(BettererIssue Issue, string End)> Read(string reportPath)
    {
        var root = JsonNode.Parse(File.ReadAllText(reportPath)) as JsonObject;
        if (root?["runs"] is not JsonArray runs || root["version"]?.ToString().StartsWith("2.", StringComparison.Ordinal) != true)
        {
            // Reading on would find no issues and pass for a perfect result.
            throw new InvalidDataException(
                $"'{reportPath}' is not a SARIF 2.x report. The C# compiler writes SARIF 1.0 by default; " +
                "set <ErrorLog>report.sarif,version=2.1</ErrorLog> in the project.");
        }

        if (runs.Count == 0 || runs.SelectMany(run => ObjectsIn(run?["invocations"])).Any(run => run["executionSuccessful"]?.GetValue<bool>() == false))
        {
            throw new InvalidDataException($"'{reportPath}' says that the tool failed or did not run, so its results are unknown.");
        }

        return
            from run in runs.OfType<JsonObject>()
            let files = ObjectsIn(run["artifacts"]).Select(artifact => artifact["location"]).ToList()
            let rules = ObjectsIn(run["tool"]?["extensions"]).Prepend(run["tool"]?["driver"])
                .SelectMany(component => ObjectsIn(component?["rules"]))
                .ToLookup(rule => rule["id"]?.GetValue<string>())
            from result in ObjectsIn(run["results"])
            where !IsSuppressed(result) && result["baselineState"]?.GetValue<string>() != "absent" // fixed since an earlier run
            let place = ObjectsIn(result["locations"]).FirstOrDefault()?["physicalLocation"]
            let ruleId = result["ruleId"]?.GetValue<string>()
            select (ToIssue(result, place, ruleId, rules[ruleId].FirstOrDefault(), files), $"{place?["region"]?["endLine"]}:{place?["region"]?["endColumn"]}");
    }

    private static BettererIssue ToIssue(JsonObject result, JsonNode? place, string? ruleId, JsonObject? rule, List<JsonNode?> files)
    {
        var file = place?["artifactLocation"];
        var uri = (file?["uri"] ?? files.ElementAtOrDefault(file?["index"]?.GetValue<int>() ?? -1)?["uri"])?.GetValue<string>();
        return new BettererIssue(ReadMessage(result["message"], rule))
        {
            File = string.IsNullOrEmpty(uri) ? null : ToPath(uri),
            Line = place?["region"]?["startLine"]?.GetValue<int>() ?? 0,
            Column = place?["region"]?["startColumn"]?.GetValue<int>() ?? 0,
            Rule = string.IsNullOrEmpty(ruleId) ? null : ruleId,

            // SARIF omits the level if it is the default of the rule, or if the result is not about a problem.
            Level = result["level"]?.GetValue<string>()
                ?? (result["kind"]?.GetValue<string>() is null or "fail" ? rule?["defaultConfiguration"]?["level"]?.GetValue<string>() ?? "warning" : "none"),
        };
    }

    // The text itself, or the ID of a text that the rule declares, and what to put into its placeholders.
    private static string ReadMessage(JsonNode? message, JsonObject? rule)
    {
        if (message?["text"] is { } text)
        {
            return text.GetValue<string>();
        }

        var id = message?["id"]?.GetValue<string>() ?? string.Empty;
        object[] arguments = [.. (message?["arguments"] as JsonArray ?? []).Select(argument => argument?.ToString() ?? string.Empty)];
        return rule?["messageStrings"]?[id]?["text"] is { } format
            ? string.Format(CultureInfo.InvariantCulture, format.GetValue<string>(), arguments)
            : string.Join(' ', arguments.Prepend(id));
    }

    // Somebody decided to live with this result. A suppression without a status counts as accepted.
    private static bool IsSuppressed(JsonObject result) =>
        result["suppressions"] is JsonArray { Count: > 0 } suppressions
        && suppressions.All(suppression => suppression?["status"]?.GetValue<string>() is null or "accepted");

    // The location is a URI, often file:///..., and special characters in it can be escaped.
    private static string ToPath(string uri) =>
        uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
            ? parsed.LocalPath
            : Uri.UnescapeDataString(uri);

    private static IEnumerable<JsonObject> ObjectsIn(JsonNode? array) => (array as JsonArray ?? []).OfType<JsonObject>();
}
