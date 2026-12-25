using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>
/// Tracks what <c>dotnet format</c> would change, with the report that <c>dotnet format --verify-no-changes --report</c>
/// writes. Use it to adopt a code style step by step.
/// </summary>
public static partial class BettererFormatTest
{
    /// <summary>Create a test in which every change that <c>dotnet format</c> would make is an issue.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="reportPath">The path of the report. A relative one starts at <see cref="BettererRunContext.BaseDirectory"/>.</param>
    /// <param name="diagnostics">
    /// The diagnostic IDs to track, such as <c>WHITESPACE</c> or <c>IDE0055</c>. <c>*</c> stands for any characters.
    /// Defaults to all.
    /// </param>
    /// <exception cref="ArgumentException">One of them is no diagnostic ID, or the list is empty.</exception>
    public static BettererTest Create(string name, string reportPath, IEnumerable<string>? diagnostics = null)
    {
        var filter = diagnostics is null ? null : new DiagnosticFilter(diagnostics);
        return new BettererTest(name, context => Read(context.GetFullPath(reportPath))
            .Distinct() // dotnet format runs the analyzers once for each target framework of a project
            .Where(issue => filter?.Includes(issue.Rule) ?? true));
    }

    private static IEnumerable<BettererIssue> Read(string reportPath)
    {
        // Skipping what does not look like a report would find no issues and pass for a perfect result.
        InvalidDataException NotAReport() => new($"'{reportPath}' is not a `dotnet format` report.");

        foreach (var document in JsonNode.Parse(File.ReadAllText(reportPath)) as JsonArray ?? throw NotAReport())
        {
            if (document is not JsonObject || document["FilePath"] is not JsonValue file || document["FileChanges"] is not JsonArray changes)
            {
                throw NotAReport();
            }

            foreach (var change in changes)
            {
                var description = change?["FormatDescription"]?.GetValue<string>() ?? throw NotAReport();
                var analyzer = FindingOfAnAnalyzer().Match(description);

                // The details of other changes, such as "Insert '\r\n'.", depend on the line endings of the machine.
                yield return new BettererIssue(analyzer.Success ? description[analyzer.Length..] : description.Split(". ")[0])
                {
                    File = file.GetValue<string>(),
                    Line = change["LineNumber"]?.GetValue<int>() ?? 0,
                    Column = change["CharNumber"]?.GetValue<int>() ?? 0,
                    Rule = change["DiagnosticId"]?.GetValue<string>(),
                    Level = analyzer.Groups["severity"].Value switch { "hidden" => "none", "info" => "note", "error" => "error", _ => "warning" },
                };
            }
        }
    }

    // For the changes of an analyzer, the description starts with its severity and its ID, which is the rule already.
    [GeneratedRegex(@"^(?<severity>hidden|info|warning|error) \w+: ")]
    private static partial Regex FindingOfAnAnalyzer();
}
