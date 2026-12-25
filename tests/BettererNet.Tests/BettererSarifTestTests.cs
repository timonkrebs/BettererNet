using Xunit;

namespace BettererNet.Tests;

public sealed class BettererSarifTestTests : TestInDirectory
{
    // In a folder of its own, to show that relative paths in it start in the base directory.
    private const string Report = "out/report.sarif";

    // Two tools wrote it, and only the second one found something. The C# compiler can declare a rule twice, such as IDE0073.
    private void WriteReport(params IEnumerable<string> results) => Write(Report, $$"""
        {
          "version": "2.1.0",
          "runs": [
            { "results": [] },
            {
              "tool": {
                "driver": { "name": "A", "rules": [ { "id": "Note", "defaultConfiguration": { "level": "note" } }, { "id": "Plain" }, { "id": "Plain" } ] },
                "extensions": [ { "name": "B", "rules": [ { "id": "Error", "defaultConfiguration": { "level": "error" } } ] } ]
              },
              "results": [ {{string.Join(", ", results)}} ]
            }
          ]
        }
        """);

    private static string Result(string properties, string uri = "A.cs", string region = """{ "startLine": 1 }""") => $$"""
        { {{properties}}, "message": { "text": "m" }, "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "{{uri}}" }, "region": {{region}} } } ] }
        """;

    private async Task<IEnumerable<string>> ListAsync(string[]? levels = null) =>
        (await FindAsync(BettererSarifTest.Create("sarif", Report, levels))).Select(issue => $"{issue} [{issue.Level}]");

    [Fact]
    public async Task WarningsAndErrors_AreIssues_UnlessTheLevelsSayOtherwise()
    {
        WriteReport(
            Result(""" "ruleId": "CA1822", "level": "warning" """, "src/Foo.cs", """{ "startLine": 10, "startColumn": 5, "endColumn": 9 }"""),
            Result(""" "ruleId": "CS0168", "level": "error" """, "src/Bar.cs", """{ "startLine": 3 }"""),
            Result(""" "ruleId": "IDE0001", "level": "note" """, "src/Foo.cs"));

        Assert.Equal(["src/Bar.cs:3 CS0168: m [error]", "src/Foo.cs:10:5 CA1822: m [warning]"], await ListAsync());
        Assert.Equal(["src/Bar.cs:3 CS0168: m [error]"], await ListAsync(["Error"]));
        Assert.Equal(["src/Foo.cs:1 IDE0001: m [note]"], await ListAsync(["none", "note"]));
    }

    [Theory]
    [InlineData(new[] { "Error", "eror" }, "'eror' is not a level. Expected: none, note, warning, error.")]
    [InlineData(new string[0], "The list of levels is empty.")]
    public void LevelsThatMatchNothing_AreRejected(string[] levels, string expected)
    {
        var error = Assert.Throws<ArgumentException>(() => BettererSarifTest.Create("Analyzers", Report, levels));

        Assert.Equal(expected, error.Message);
    }

    [Fact]
    public async Task ResultWithoutARuleOrAPlace_IsKept()
    {
        WriteReport(
            """{ "ruleId": "X", "message": { "text": "no location" } }""",
            """{ "ruleId": "X", "message": { "text": "no region" }, "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "A.cs" } } } ] }""",
            """{ "message": { "text": "only text" } }""");

        Assert.Equal(["X: no location [warning]", "only text [warning]", "A.cs X: no region [warning]"], await ListAsync());
    }

    // Instead of repeating a path or a text, a result can say where the run has it.
    [Fact]
    public async Task PathsAndTexts_CanBeElsewhereInTheReport()
    {
        Write(Report, """
            {
              "version": "2.1.0",
              "runs": [
                {
                  "tool": { "driver": { "rules": [ { "id": "X", "messageStrings": { "default": { "text": "'{0}' hides '{1}', {{see}} the docs" } } } ] } },
                  "artifacts": [ { "location": { "uri": "A.cs" } }, { "location": { "uri": "src/B%20C.cs" } } ],
                  "results": [
                    {
                      "ruleId": "X",
                      "message": { "id": "default", "arguments": [ "a", "b" ] },
                      "locations": [ { "physicalLocation": { "artifactLocation": { "index": 1 }, "region": { "startLine": 4 } } } ]
                    },
                    { "ruleId": "X", "message": { "id": "unknown", "arguments": [ "a" ] }, "locations": [ { "physicalLocation": { "artifactLocation": { "index": 9 } } } ] }
                  ]
                }
              ]
            }
            """);

        Assert.Equal(["X: unknown a [warning]", "src/B C.cs:4 X: 'a' hides 'b', {see} the docs [warning]"], await ListAsync());
    }

    [Theory]
    [InlineData("ROOT/src/App.cs", "src/App.cs")]
    [InlineData("ROOT/My%20App/C%23.cs", "My App/C#.cs")]
    [InlineData("My%20App/C%23.cs", "My App/C#.cs")]
    [InlineData("My App/C#.cs", "My App/C#.cs")] // not every tool escapes paths
    [InlineData("100%.cs", "100%.cs")]
    [InlineData("https://example.com/login", "https://example.com/login")] // a scanner for web sites
    public async Task Uri_BecomesAPathInTheBaseDirectory(string uri, string expected)
    {
        WriteReport(Result(""" "ruleId": "X" """, uri.Replace("ROOT", new Uri(Root).AbsoluteUri)));

        Assert.Equal([$"{expected}:1 X: m [warning]"], await ListAsync());
    }

    [Fact]
    public async Task SuppressedResults_AreLeftOut_UnlessTheSuppressionIsNotAccepted()
    {
        WriteReport(
            Result(""" "ruleId": "Open", "suppressions": [] """),
            Result(""" "ruleId": "InSource", "suppressions": [ { "kind": "inSource" } ] """),
            Result(""" "ruleId": "Accepted", "suppressions": [ { "kind": "external", "status": "accepted" } ] """),
            Result(""" "ruleId": "Rejected", "suppressions": [ { "kind": "external", "status": "rejected" } ] """),
            Result(""" "ruleId": "Reviewed", "suppressions": [ { "kind": "inSource" }, { "kind": "external", "status": "underReview" } ] """));

        Assert.Equal(["A.cs:1 Open: m [warning]", "A.cs:1 Rejected: m [warning]", "A.cs:1 Reviewed: m [warning]"], await ListAsync());
    }

    [Fact]
    public async Task MissingLevel_IsTheDefaultOfTheRule_OrNoneIfThereIsNoProblem()
    {
        WriteReport(
            Result(""" "ruleId": "Note" """),
            Result(""" "ruleId": "Plain" """),
            Result(""" "ruleId": "Error", "kind": "fail" """),
            Result(""" "ruleId": "Error", "kind": "pass" """, "Passed.cs"));

        Assert.Equal(["A.cs:1 Error: m [error]", "A.cs:1 Plain: m [warning]"], await ListAsync());
        Assert.Equal(["A.cs:1 Error: m [error]"], await ListAsync(["error"]));
        Assert.Equal(["Passed.cs:1 Error: m [none]"], await ListAsync(["none"]));
    }

    // Several can start at the same place, for example in a.B.C, where both a and a.B can be null.
    [Fact]
    public async Task EveryResult_Counts()
    {
        const string rule = """ "ruleId": "CS8602" """;
        var (first, second) = (Result(rule, region: """{ "startLine": 1, "endColumn": 2 }"""), Result(rule, region: """{ "startLine": 1, "endColumn": 4 }"""));
        WriteReport(first, second, first); // the last one is a copy, for example from the build for another target framework

        Assert.Equal(["A.cs:1 CS8602: m [warning]", "A.cs:1 CS8602: m [warning]"], await ListAsync());
    }

    [Fact]
    public async Task ResultThatTheToolCallsFixed_IsLeftOut()
    {
        WriteReport(Result(""" "ruleId": "Fixed", "baselineState": "absent" """), Result(""" "ruleId": "Known", "baselineState": "unchanged" """));

        Assert.Equal(["A.cs:1 Known: m [warning]"], await ListAsync());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{ "version": "2.1.0" }""")]
    [InlineData("""{ "version": "1.0.0", "runs": [ { "results": [] } ] }""")] // what the C# compiler writes by default
    [InlineData("""{ "version": "2.1.0", "runs": [] }""")]
    [InlineData("""{ "version": "2.1.0", "runs": [ { "results": [] }, { "invocations": [ { "executionSuccessful": false } ], "results": [] } ] }""")]
    public async Task ReportWithoutKnownResults_Fails_InsteadOfLookingClean(string json)
    {
        Write(Report, json);

        var run = await RunAsync(BettererSarifTest.Create("sarif", Report));

        Assert.Equal(BettererRunStatus.Failed, run.Status);
        Assert.Contains("report.sarif", run.Reason);
    }

    [Theory]
    [InlineData(""" "results": [] """)]
    [InlineData(""" "invocations": [ { "executionSuccessful": true } ], "results": null """)]
    public async Task ReportWithoutResults_IsClean(string run)
    {
        Write(Report, $$"""{ "version": "2.1.0", "runs": [ { {{run}} } ] }""");

        Assert.Empty(await ListAsync());
    }
}
