using System.Text.Json.Nodes;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererSarifReporterTests : ReporterTest
{
    private string SarifPath => PathOf("reports/betterer.sarif");

    private BettererSarifReporter Reporter => new(SarifPath, Root);

    private JsonNode Run => JsonNode.Parse(File.ReadAllText(SarifPath))!["runs"]![0]!;

    [Theory]
    [InlineData("betterernet start")]
    [InlineData("dotnet betterer.cs -- start")]
    public async Task Report_DescribesTheIssues_AndTheirRules(string startCommand)
    {
        await ReportAsync(Reporter,
        [
            new("Nullable warnings", _ =>
            [
                new("Possible null reference return.") { File = "src/A.cs", Line = 14, Column = 20, Rule = "CS8603", Level = "error" },
                new("Possible null reference return.") { File = "src/B.cs", Rule = "CS8603" },
                new("Possible null reference return.") { File = "src/C.cs", Rule = "CS8603", Line = 7 },
            ]),
            new("Installer in MB", () => 3.5),
        ], startCommand: startCommand);

        // The reporter escapes characters such as ` as \u0060. That says the same, so compare what it says.
        var expected = JsonNode.Parse($$"""
            {
              "$schema": "https://json.schemastore.org/sarif-2.1.0.json",
              "version": "2.1.0",
              "runs": [
                {
                  "tool": {
                    "driver": {
                      "name": "BettererNet",
                      "rules": [
                        {
                          "id": "CS8603",
                          "shortDescription": { "text": "CS8603" },
                          "fullDescription": { "text": "Betterer tracks this issue. A new one fails the run, and the recorded ones can only get fewer." },
                          "help": { "text": "Fix the issue and run `{{startCommand}}`, which records that it is gone. To accept a new issue instead, run `{{startCommand}} --update`. Then commit the results file." },
                          "properties": { "tags": [ "Nullable warnings" ] }
                        }
                      ]
                    }
                  },
                  "invocations": [ { "executionSuccessful": true, "toolExecutionNotifications": [] } ],
                  "results": [
                    {
                      "ruleId": "CS8603",
                      "level": "error",
                      "message": { "text": "Possible null reference return." },
                      "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "src/A.cs" }, "region": { "startLine": 14, "startColumn": 20 } } } ]
                    },
                    {
                      "ruleId": "CS8603",
                      "level": "warning",
                      "message": { "text": "Possible null reference return." },
                      "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "src/B.cs" } } } ]
                    },
                    {
                      "ruleId": "CS8603",
                      "level": "warning",
                      "message": { "text": "Possible null reference return." },
                      "locations": [ { "physicalLocation": { "artifactLocation": { "uri": "src/C.cs" }, "region": { "startLine": 7, "startColumn": 1 } } } ]
                    }
                  ]
                }
              ]
            }
            """)!;
        Assert.Equal(expected.ToJsonString(), JsonNode.Parse(File.ReadAllText(SarifPath))!.ToJsonString());
    }

    [Fact]
    public async Task Rule_NamesTheTestsThatReportIt()
    {
        var issue = new BettererIssue("Possible null reference return.") { File = "A.cs", Line = 1, Rule = "CS8603" };
        await ReportAsync(Reporter,
        [
            new("No TODOs", _ => [new("TODO") { File = "A.cs" }]), // without a rule, it stands for its test
            new("Warnings", _ => [issue, issue with { Line = 2 }]),
            new("Nullable", _ => [issue]),
        ]);

        Assert.Equal(
            ["CS8603: Warnings, Nullable", "No TODOs: No TODOs"],
            Run["tool"]!["driver"]!["rules"]!.AsArray().Select(rule => $"{rule!["id"]}: {string.Join(", ", rule["properties"]!["tags"]!.AsArray())}"));
    }

    [Fact]
    public async Task Issues_ComeBackThroughTheImport()
    {
        BettererIssue[] issues =
        [
            new("mark static") { File = "Foo.cs", Line = 10, Column = 5, Rule = "CA1822", Level = "note" },
            new("Possible null reference return.") { File = "Foo.cs", Line = 14, Column = 20, Rule = "CS8603", Level = "error" },
            new("\"100%\" of \\ List<T> & `x`\r\nin Größe 😀") { File = "C#/Größe 100%.cs", Line = 1, Column = 1, Rule = "a/b#c", Level = "none" },
            new("issue") { File = "Bar.cs" },
        ];

        await ReportAsync(Reporter, [new("Analyzers", _ => issues)]);

        Assert.Equal(
            new BettererIssues(issues).All.Select(issue => issue with { Rule = issue.Rule ?? "Analyzers" }),
            await FindAsync(BettererSarifTest.Create("Import", SarifPath, ["none", "note", "warning", "error"])));
    }

    [Theory]
    [InlineData("../outside/My App/A.cs")]
    [InlineData("/another/machine/My App/A.cs")]
    public async Task PathsFromElsewhere_ComeBackThroughTheImport(string file)
    {
        await ReportAsync(Reporter, [new("No TODOs", _ => [new("TODO") { File = file }])]);

        Assert.Equal(file, Assert.Single(await FindAsync(BettererSarifTest.Create("Import", SarifPath))).File);
    }

    [Fact]
    public async Task SameIssueOfTwoTests_ComesBackOnce()
    {
        var issue = new BettererIssue("Possible null reference return.") { File = "A.cs", Line = 1, Column = 2, Rule = "CS8603" };
        await ReportAsync(Reporter, [new("Warnings", _ => [issue]), new("Errors", _ => [issue with { Level = "error" }])]);

        // The level does not tell issues apart. Otherwise, another severity would be progress, or a new issue.
        Assert.Single(await FindAsync(BettererSarifTest.Create("Import", SarifPath)));
    }

    [Fact]
    public async Task Paths_AreUrisFromTheRootOfTheRepository()
    {
        Directory.CreateDirectory(PathOf(".git"));
        Write("tool/C#/Größe 100%.cs");

        await ReportAsync(new BettererSarifReporter(SarifPath, PathOf("tool")), [new("No TODOs", _ => [new("TODO") { File = "C#/Größe 100%.cs" }])]);

        Assert.Equal(
            "tool/C%23/Gr%C3%B6%C3%9Fe%20100%25.cs",
            (string?)Run["results"]![0]!["locations"]![0]!["physicalLocation"]!["artifactLocation"]!["uri"]);
        Assert.Equal("tool/C#/Größe 100%.cs", Assert.Single(await FindAsync(BettererSarifTest.Create("Import", SarifPath))).File);
    }

    [Fact]
    public async Task EachResult_HasALocation()
    {
        await ReportAsync(Reporter, [new("Layers", () => ["App.Order"]), new("No TODOs", _ => [new("TODO") { File = "A.cs" }])]);

        // GitHub Code Scanning does not accept a result without one.
        Assert.All(Run["results"]!.AsArray(), result => Assert.NotNull(result!["locations"]));
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(9, true)] // worse, but the test did its work
    [InlineData(double.NaN, false)]
    public async Task FailedTest_MarksTheReportAsUnsuccessful(double size, bool expected)
    {
        await RunAsync(new BettererTest("Size", () => 3));

        await ReportAsync(Reporter, [new("Size", () => size)]);

        var invocation = Run["invocations"]![0]!;
        Assert.Equal(expected, (bool)invocation["executionSuccessful"]!);
        Assert.Equal(
            expected ? [] : ["error: Size failed: NaN cannot be compared with other numbers."],
            invocation["toolExecutionNotifications"]!.AsArray().Select(notification => $"{notification!["level"]}: {notification["message"]!["text"]}"));
    }
}
