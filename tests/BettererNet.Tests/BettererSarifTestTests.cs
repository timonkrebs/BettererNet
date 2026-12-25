using Xunit;

namespace BettererNet.Tests;

public sealed class BettererSarifTestTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteSarif(string json)
    {
        var path = Path.Combine(_dir, "report.sarif");
        File.WriteAllText(path, json);
        return path;
    }

    private static async Task<BettererFileIssues> Run(BettererTest<BettererFileIssues> test) =>
        BettererFileIssuesSerializer.Instance.Deserialize((await test.RunAsync(null, new BettererRunContext())).Result);

    private const string Sample = """
        {
          "version": "2.1.0",
          "runs": [
            {
              "tool": { "driver": { "name": "TestAnalyzer" } },
              "results": [
                { "ruleId": "CA1822", "level": "warning", "message": { "text": "Mark static" },
                  "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "src/Foo.cs" }, "region": { "startLine": 10, "startColumn": 5, "endColumn": 9 } } } ] },
                { "ruleId": "CS0168", "level": "error", "message": { "text": "Unused variable" },
                  "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "src/Bar.cs" }, "region": { "startLine": 3 } } } ] },
                { "ruleId": "IDE0001", "level": "note", "message": { "text": "Simplify name" },
                  "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "src/Foo.cs" }, "region": { "startLine": 1 } } } ] }
              ]
            }
          ]
        }
        """;

    [Fact]
    public async Task ImportsWarningsAndErrors_ExcludesNotes()
    {
        var issues = await Run(BettererSarifTest.Create("sarif", WriteSarif(Sample)));

        Assert.Equal(2, issues.TotalCount);
        Assert.True(issues.Files.ContainsKey("src/Foo.cs"));
        Assert.True(issues.Files.ContainsKey("src/Bar.cs"));
    }

    [Fact]
    public async Task ParsesLineColumnAndMessage()
    {
        var issues = await Run(BettererSarifTest.Create("sarif", WriteSarif(Sample)));

        var issue = Assert.Single(issues.Files["src/Foo.cs"]);
        Assert.Equal(10, issue.Line);
        Assert.Equal(5, issue.Column);
        Assert.Equal(4, issue.Length);
        Assert.Contains("CA1822", issue.Message);
    }

    [Fact]
    public async Task RespectsLevelFilter()
    {
        var issues = await Run(BettererSarifTest.Create("sarif", WriteSarif(Sample), levels: new HashSet<string> { "error" }));

        Assert.Equal(1, issues.TotalCount);
        Assert.True(issues.Files.ContainsKey("src/Bar.cs"));
    }

    [Fact]
    public void UnknownLevel_IsRejected_InsteadOfMatchingNothing()
    {
        var error = Assert.Throws<ArgumentException>(
            () => BettererSarifTest.Create("Analyzers", "report.sarif", levels: new HashSet<string> { "Error", "eror" }));

        Assert.Equal("Test 'Analyzers': 'eror' is not a level. Expected: none, note, warning, error.", error.Message);
    }

    [Fact]
    public async Task SkipsResultsWithoutLocation()
    {
        var json = """
            { "version": "2.1.0", "runs": [ { "results": [
              { "ruleId": "X", "level": "warning", "message": { "text": "no location" } }
            ] } ] }
            """;

        var issues = await Run(BettererSarifTest.Create("sarif", WriteSarif(json)));

        Assert.Equal(0, issues.TotalCount);
    }

    [Theory]
    [InlineData("file:///work/src/App.cs", "src/App.cs")]
    [InlineData("file:///work/My%20App/C%23.cs", "My App/C#.cs")]
    [InlineData("My%20App/C%23.cs", "My App/C#.cs")]
    [InlineData("My App/C#.cs", "My App/C#.cs")] // not every tool escapes paths
    [InlineData("100%.cs", "100%.cs")]
    public async Task ReadsUrisAsRelativePaths(string uri, string expected)
    {
        var json = $$"""
            { "version": "2.1.0", "runs": [ { "results": [
              { "ruleId": "X", "level": "warning", "message": { "text": "m" },
                "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "{{uri}}" }, "region": { "startLine": 4 } } } ] }
            ] } ] }
            """;

        var issues = await Run(BettererSarifTest.Create("sarif", WriteSarif(json), baseDirectory: "/work"));

        Assert.Equal([expected], issues.Files.Keys);
    }

    [Fact]
    public async Task SkipsSuppressedResults_UnlessTheSuppressionIsNotAccepted()
    {
        const string location = """[ { "physicalLocation": { "artifactLocation": { "uri": "A.cs" }, "region": { "startLine": 1 } } } ]""";
        var json = $$"""
            { "version": "2.1.0", "runs": [ { "results": [
              { "ruleId": "Open", "level": "warning", "message": { "text": "m" }, "suppressions": [], "locations": {{location}} },
              { "ruleId": "InSource", "level": "warning", "message": { "text": "m" }, "suppressions": [ { "kind": "inSource" } ], "locations": {{location}} },
              { "ruleId": "Accepted", "level": "warning", "message": { "text": "m" }, "suppressions": [ { "kind": "external", "status": "accepted" } ], "locations": {{location}} },
              { "ruleId": "Rejected", "level": "warning", "message": { "text": "m" }, "suppressions": [ { "kind": "external", "status": "rejected" } ], "locations": {{location}} }
            ] } ] }
            """;

        var issues = await Run(BettererSarifTest.Create("sarif", WriteSarif(json)));

        Assert.Equal(new[] { "Open: m", "Rejected: m" }, issues.Files["A.cs"].Select(issue => issue.Message).Order());
    }

    [Fact]
    public async Task MissingLevel_IsTheDefaultOfTheRule()
    {
        const string location = """[ { "physicalLocation": { "artifactLocation": { "uri": "A.cs" }, "region": { "startLine": 1 } } } ]""";
        var json = $$"""
            { "version": "2.1.0", "runs": [ {
              "tool": {
                "driver": { "name": "A", "rules": [ { "id": "Note", "defaultConfiguration": { "level": "note" } }, { "id": "Plain" } ] },
                "extensions": [ { "name": "B", "rules": [ { "id": "Error", "defaultConfiguration": { "level": "error" } } ] } ]
              },
              "results": [
                { "ruleId": "Note", "message": { "text": "m" }, "locations": {{location}} },
                { "ruleId": "Plain", "message": { "text": "m" }, "locations": {{location}} },
                { "ruleId": "Error", "message": { "text": "m" }, "locations": {{location}} }
              ]
            } ] }
            """;

        var all = await Run(BettererSarifTest.Create("sarif", WriteSarif(json)));
        var errors = await Run(BettererSarifTest.Create("sarif", WriteSarif(json), levels: new HashSet<string> { "error" }));

        Assert.Equal(new[] { "Error: m", "Plain: m" }, all.Files["A.cs"].Select(issue => issue.Message).Order());
        Assert.Equal(new[] { "Error: m" }, errors.Files["A.cs"].Select(issue => issue.Message));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{ "version": "2.1.0" }""")]
    [InlineData("""{ "version": "1.0.0", "runs": [ { "results": [] } ] }""")] // what the C# compiler writes by default
    public async Task UnsupportedReport_Fails_InsteadOfLookingClean(string json)
    {
        var summary = await BettererSarifTest.Create("sarif", WriteSarif(json)).RunAsync(null, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Failed, summary.Status);
        Assert.Contains("report.sarif", summary.Error!.Message);
    }

    [Fact]
    public async Task ClampsMissingRegionToLineOne()
    {
        var json = """
            { "version": "2.1.0", "runs": [ { "results": [
              { "ruleId": "X", "level": "warning", "message": { "text": "m" },
                "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "A.cs" } } } ] }
            ] } ] }
            """;

        var issues = await Run(BettererSarifTest.Create("sarif", WriteSarif(json)));

        var issue = Assert.Single(issues.Files["A.cs"]);
        Assert.Equal(1, issue.Line);
        Assert.Equal(1, issue.Column);
    }
}
