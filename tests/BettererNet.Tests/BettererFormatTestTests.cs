using System.Text.Json;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererFormatTestTests : TestInDirectory
{
    // In a folder of its own, to show that relative paths in it start in the base directory.
    private const string Report = "out/format-report.json";

    private static readonly BettererTest Test = BettererFormatTest.Create("format", Report);

    // The report has absolute paths. The results must not, because they are committed.
    public BettererFormatTestTests() => Write(Report, $$"""
        [
          {
            "DocumentId": { "ProjectId": { "Id": "p" }, "Id": "d" },
            "FileName": "Program.cs",
            "FilePath": {{JsonSerializer.Serialize(PathOf("src/Program.cs"))}},
            "FileChanges": [
              { "LineNumber": 12, "CharNumber": 1, "DiagnosticId": "WHITESPACE", "FormatDescription": "Fix whitespace formatting." },
              { "LineNumber": 20, "CharNumber": 5, "DiagnosticId": "IDE0040", "FormatDescription": "Add accessibility modifiers." }
            ]
          },
          {
            "FileName": "Other.cs",
            "FilePath": {{JsonSerializer.Serialize(PathOf("src/Other.cs"))}},
            "FileChanges": [
              { "LineNumber": 3, "CharNumber": 2, "DiagnosticId": "IMPORTS", "FormatDescription": "Sort imports." }
            ]
          }
        ]
        """);

    [Theory]
    [InlineData(null, new[] { "src/Other.cs:3:2 IMPORTS", "src/Program.cs:12:1 WHITESPACE", "src/Program.cs:20:5 IDE0040" })]
    [InlineData(new[] { "WHITESPACE" }, new[] { "src/Program.cs:12:1 WHITESPACE" })]
    [InlineData(new[] { "Imports", "ide*" }, new[] { "src/Other.cs:3:2 IMPORTS", "src/Program.cs:20:5 IDE0040" })]
    public async Task EveryChange_IsAnIssue_UnlessTheDiagnosticsLeaveItOut(string[]? diagnostics, string[] expected)
    {
        var issues = await FindAsync(BettererFormatTest.Create("format", Report, diagnostics));

        Assert.Equal(expected, issues.Select(issue => $"{issue.File}:{issue.Line}:{issue.Column} {issue.Rule}"));
    }

    [Fact]
    public void DiagnosticsThatMatchNothing_AreRejected()
    {
        Assert.Throws<ArgumentException>(() => BettererFormatTest.Create("format", Report, ["WHITESPACE, IMPORTS"]));
        Assert.Throws<ArgumentException>(() => BettererFormatTest.Create("format", Report, []));
    }

    [Fact]
    public async Task Rule_IsNoPartOfTheMessage()
    {
        var issues = await FindAsync(BettererFormatTest.Create("format", Report, ["IMPORTS"]));

        Assert.Equal(new BettererIssue("Sort imports.") { File = "src/Other.cs", Line = 3, Column = 2, Rule = "IMPORTS" }, Assert.Single(issues));
    }

    [Theory]
    [InlineData("hidden", "none")]
    [InlineData("info", "note")]
    [InlineData("error", "error")]
    public async Task FindingOfAnAnalyzer_HasItsLevel_AndNeitherLevelNorRuleInTheMessage(string severity, string level)
    {
        // In front of what an analyzer says, dotnet format writes the severity and the rule.
        Write(Report, $$"""
            [ { "FileName": "A.cs", "FilePath": "A.cs", "FileChanges": [
              { "LineNumber": 8, "CharNumber": 9, "DiagnosticId": "IDE0040", "FormatDescription": "{{severity}} IDE0040: Accessibility modifiers required. Add them" } ] } ]
            """);

        var issue = Assert.Single(await FindAsync(Test));

        Assert.Equal(new BettererIssue("Accessibility modifiers required. Add them") { File = "A.cs", Line = 8, Column = 9, Rule = "IDE0040", Level = level }, issue);
    }

    [Theory]
    [InlineData("Fix whitespace formatting. Replace 3 characters with '\\n'.")]
    [InlineData("Fix whitespace formatting. Replace 4 characters with '\\r\\n'.")]
    public async Task LineEndingsOfTheMachine_AreNotInTheMessage(string description)
    {
        Write(Report, $$"""
            [ { "FilePath": "A.cs", "FileChanges": [ { "DiagnosticId": "WHITESPACE", "FormatDescription": {{JsonSerializer.Serialize(description)}} } ] } ]
            """);

        Assert.Equal("Fix whitespace formatting", Assert.Single(await FindAsync(Test)).Message);
    }

    [Fact]
    public async Task ProjectWithSeveralTargetFrameworks_HasEachFindingOnce()
    {
        // Only the run for the first one sees the changes of whitespace, so its lines in A.cs and B.cs are one too high.
        // With EnforceCodeStyleInBuild, a finding is in the report twice. And the level can be different for a framework.
        (string Framework, string File, string Rule, int[] Lines)[] changes =
        [
            ("net10.0", "A.cs", "WHITESPACE", [1]), ("net10.0", "B.cs", "IMPORTS", [1]),
            ("net10.0", "A.cs", "IDE0040", [3, 4]), ("net10.0", "B.cs", "IDE0040", [3, 6]), ("net10.0", "C.cs", "IDE0040", [2, 5]),
            ("net9.0", "A.cs", "IDE0040", [2, 3, 8]), ("net9.0", "B.cs", "IDE0040", [2]), ("net9.0", "C.cs", "IDE0040", [2, 8, 8]),
            ("net8.0", "A.cs", "IDE0040", [2, 3, 9]), ("net8.0", "B.cs", "IDE0040", [2]), ("net8.0", "C.cs", "IDE0040", [2]),
            ("net10.0", "A.cs", "IDE0011", [6]), ("net8.0", "A.cs", "IDE0011", [5]), ("net8.0", "B.cs", "IDE0011", [7]),
        ];
        Write(Report, JsonSerializer.Serialize(changes.Select(change => new
        {
            DocumentId = new { Id = $"{change.File} for {change.Framework}" },
            FilePath = change.File,
            FileChanges = change.Lines.Select(line => new
            {
                LineNumber = line,
                DiagnosticId = change.Rule,
                FormatDescription = $"{(change.Framework == "net8.0" ? "error" : "warning")} {change.Rule}: x",
            }),
        })));

        var issues = await FindAsync(BettererFormatTest.Create("format", Report, ["IDE*"]));

        Assert.Equal(
            ["A.cs:2", "A.cs:3", "A.cs:5", "A.cs:8", "A.cs:9", "B.cs:3", "B.cs:6", "B.cs:7", "C.cs:2", "C.cs:5", "C.cs:8"],
            issues.Select(issue => $"{issue.File}:{issue.Line}"));
    }

    [Fact]
    public async Task ChangeWithoutAPositionOrARule_IsKept()
    {
        Write(Report, """
            [ { "FilePath": "A.cs", "FileChanges": [ { "DiagnosticId": "WHITESPACE", "FormatDescription": "x" }, { "FormatDescription": "y" } ] } ]
            """);

        var issues = await FindAsync(Test);

        Assert.Equal(["A.cs WHITESPACE: x", "A.cs y"], issues.Select(issue => issue.ToString()));
    }

    [Fact]
    public async Task EmptyReport_IsClean()
    {
        Write(Report, "[]");

        Assert.Empty(await FindAsync(Test));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""[ { "version": "2.1.0", "runs": [] } ]""")]
    [InlineData("""[ { "FilePath": "A.cs" } ]""")]
    [InlineData("""[ { "FileName": "A.cs", "FileChanges": [] } ]""")] // the name alone does not say which file it is
    [InlineData("""[ { "FilePath": "A.cs", "FileChanges": [ {} ] } ]""")]
    public async Task AnythingElse_Fails_InsteadOfLookingClean(string json)
    {
        Write(Report, json);

        var run = await RunAsync(Test);

        Assert.Equal(BettererRunStatus.Failed, run.Status);
        Assert.Contains("format-report.json", run.Reason);
    }
}
