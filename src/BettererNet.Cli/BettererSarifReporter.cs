using System.Text.Json;
using System.Text.Json.Nodes;

namespace BettererNet.Cli;

/// <summary>
/// Writes the current file-test issues as a SARIF 2.1.0 report — the inverse of
/// <c>BettererSarifTest</c> — so results can be uploaded to GitHub Code Scanning or other tools.
/// </summary>
public sealed class BettererSarifReporter : IBettererReporter
{
    private readonly string _path;
    private readonly List<BettererRunSummary> _runs = new();

    /// <summary>Create a reporter that writes the SARIF report to <paramref name="path"/>.</summary>
    public BettererSarifReporter(string path) => _path = path;

    /// <inheritdoc />
    public void ReportRun(BettererRunSummary run) => _runs.Add(run);

    /// <inheritdoc />
    public void ReportSuite(BettererSuiteSummary suite)
    {
        var results = new JsonArray();
        var ruleIds = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var run in _runs)
        {
            if (run.Result is not JsonObject)
            {
                continue; // only file tests carry per-issue locations
            }

            var issues = BettererFileIssuesSerializer.Instance.Deserialize(run.Result);
            foreach (var (file, fileIssues) in issues.Files)
            {
                var uri = ToUri(BettererRepositoryPath.Of(file, run.BaseDirectory));
                foreach (var issue in fileIssues)
                {
                    ruleIds.Add(run.Name);
                    results.Add(new JsonObject
                    {
                        ["ruleId"] = run.Name,
                        ["level"] = "warning",
                        ["message"] = new JsonObject { ["text"] = issue.Message },
                        ["locations"] = new JsonArray(new JsonObject
                        {
                            ["physicalLocation"] = new JsonObject
                            {
                                ["artifactLocation"] = new JsonObject { ["uri"] = uri },
                                ["region"] = new JsonObject { ["startLine"] = issue.Line, ["startColumn"] = issue.Column },
                            },
                        }),
                    });
                }
            }
        }

        // A test that could not run contributes no results, which must not be mistaken for a clean result.
        var failures = new JsonArray();
        foreach (var run in _runs.Where(run => run.Status == BettererRunStatus.Failed))
        {
            failures.Add(new JsonObject
            {
                ["level"] = "error",
                ["message"] = new JsonObject { ["text"] = $"{run.Name}: {run.Error?.Message}" },
            });
        }

        var rules = new JsonArray();
        foreach (var id in ruleIds)
        {
            // GitHub Code Scanning shows these texts next to the issues.
            rules.Add(new JsonObject
            {
                ["id"] = id,
                ["shortDescription"] = new JsonObject { ["text"] = id },
                ["fullDescription"] = new JsonObject
                {
                    ["text"] = $"Betterer tracks this issue in the test '{id}'. A new issue fails the run, and the recorded ones can only get fewer.",
                },
                ["help"] = new JsonObject
                {
                    ["text"] = "Fix the issue and run `betterernet start`, which records that it is gone. " +
                        "To accept a new issue instead, run `betterernet start --update`. Then commit the results file.",
                },
            });
        }

        var sarif = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject { ["driver"] = new JsonObject { ["name"] = "BettererNet", ["rules"] = rules } },
                ["invocations"] = new JsonArray(new JsonObject
                {
                    ["executionSuccessful"] = failures.Count == 0,
                    ["toolExecutionNotifications"] = failures,
                }),
                ["results"] = results,
            }),
        };

        var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_path, sarif.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    // In a URI, characters such as spaces and # have to be escaped.
    private static string ToUri(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}

/// <summary>Fans a run out to several reporters (e.g. console plus a SARIF file).</summary>
public sealed class BettererCompositeReporter : IBettererReporter
{
    private readonly IReadOnlyList<IBettererReporter> _reporters;

    /// <summary>Create a reporter that forwards every call to each of <paramref name="reporters"/>, in order.</summary>
    public BettererCompositeReporter(params IBettererReporter[] reporters) => _reporters = reporters;

    /// <inheritdoc />
    public void ReportRun(BettererRunSummary run)
    {
        foreach (var reporter in _reporters)
        {
            reporter.ReportRun(run);
        }
    }

    /// <inheritdoc />
    public void ReportSuite(BettererSuiteSummary suite)
    {
        foreach (var reporter in _reporters)
        {
            reporter.ReportSuite(suite);
        }
    }
}
