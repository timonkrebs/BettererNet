using System.Text.Json;
using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>Writes the current issues as a SARIF 2.1.0 report, for example for GitHub Code Scanning.</summary>
internal sealed class BettererSarifReporter(string path, string baseDirectory) : IBettererReporter
{
    public void ReportSuite(BettererSuiteSummary suite)
    {
        // GitHub refuses a report with an issue that has no file, such as the name of a type. An issue without a rule stands
        // for its test.
        var issues =
        (
            from run in suite.Runs
            from issue in (run.Result as BettererIssues)?.All ?? []
            where issue.File is not null
            select (Rule: issue.Rule ?? run.Test.Name, Test: run.Test.Name, Issue: issue)
        ).ToList();

        // A test that could not run has no issues, which must not pass for a perfect result.
        var failures = suite.Runs.Where(run => run.Status == BettererRunStatus.Failed).ToList();

        var report = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject
                {
                    ["driver"] = new JsonObject
                    {
                        ["name"] = "BettererNet",
                        ["rules"] = ToArray(issues.GroupBy(item => item.Rule, item => item.Test).OrderBy(rule => rule.Key, StringComparer.Ordinal).Select(rule => ToRule(rule, suite.StartCommand))),
                    },
                },
                ["invocations"] = new JsonArray(new JsonObject
                {
                    ["executionSuccessful"] = failures.Count == 0,
                    ["toolExecutionNotifications"] = ToArray(failures.Select(run => new JsonObject
                    {
                        ["level"] = "error",
                        ["message"] = Text($"{run.Test.Name} {run.Reason}"),
                    })),
                }),
                ["results"] = ToArray(issues.Select(item => ToResult(item.Rule, item.Issue))),
            }),
        };

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, report.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    // GitHub Code Scanning shows these texts next to an issue, and lets people filter by the tags. It takes ten of them, and
    // refuses a report with more than twenty.
    private static JsonObject ToRule(IGrouping<string, string> testsByRule, string startCommand) => new()
    {
        ["id"] = testsByRule.Key,
        ["shortDescription"] = Text(testsByRule.Key),
        ["fullDescription"] = Text("Betterer tracks this issue. A new one fails the run, and the recorded ones can only get fewer."),
        ["help"] = Text(
            $"Fix the issue and run `{startCommand}`, which records that it is gone. To accept a new issue instead, run " +
            $"`{startCommand} --update`. Then commit the results file."),
        ["properties"] = new JsonObject { ["tags"] = ToArray(testsByRule.Distinct().Take(10).Select(test => JsonValue.Create(test))) },
    };

    private JsonObject ToResult(string rule, BettererIssue issue)
    {
        var place = new JsonObject { ["artifactLocation"] = new JsonObject { ["uri"] = ToUri(BettererRepositoryPath.Of(issue.File!, baseDirectory)) } };
        if (issue.Line > 0)
        {
            place["region"] = new JsonObject { ["startLine"] = issue.Line, ["startColumn"] = Math.Max(1, issue.Column) };
        }

        return new JsonObject
        {
            ["ruleId"] = rule,
            ["level"] = issue.Level,
            ["message"] = Text(issue.Message),
            ["locations"] = new JsonArray(new JsonObject { ["physicalLocation"] = place }),
        };
    }

    private static JsonObject Text(string text) => new() { ["text"] = text };

    private static JsonArray ToArray(IEnumerable<JsonNode> items) => new([.. items]);

    // In a URI, characters such as spaces and # have to be escaped.
    private static string ToUri(string file) => string.Join('/', file.Split('/').Select(Uri.EscapeDataString));
}
