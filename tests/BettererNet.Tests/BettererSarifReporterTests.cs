using System.Text.Json.Nodes;
using BettererNet.Cli;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererSarifReporterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task WritesSarifReport_ThatRoundTripsThroughImport()
    {
        var path = Path.Combine(_dir, "out.sarif");
        var reporter = new BettererSarifReporter(path);
        var result = BettererFileIssuesSerializer.Instance.Serialize(
            new BettererFileIssues().Add("Foo.cs", 10, 5, 3, "CA1822: mark static").Add("Bar.cs", 1, 1, 0, "issue"));
        var run = new BettererRunSummary { Name = "Analyzers", Status = BettererRunStatus.New, Result = result };

        reporter.ReportRun(run);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { run } });

        Assert.True(File.Exists(path));
        var text = await File.ReadAllTextAsync(path);
        Assert.Contains("\"version\": \"2.1.0\"", text);
        Assert.Contains("CA1822", text);

        // GitHub Code Scanning shows what a rule is about.
        var rule = Assert.Single(JsonNode.Parse(text)!["runs"]![0]!["tool"]!["driver"]!["rules"]!.AsArray())!;
        Assert.Equal("Analyzers", rule["shortDescription"]!["text"]!.GetValue<string>());
        Assert.Contains("'Analyzers'", rule["fullDescription"]!["text"]!.GetValue<string>());
        Assert.Contains("betterernet start", rule["help"]!["text"]!.GetValue<string>());

        // Re-importing the exported SARIF yields the same two issues.
        var reimported = BettererFileIssuesSerializer.Instance.Deserialize(
            (await BettererSarifTest.Create("x", path).RunAsync(null, new BettererRunContext())).Result);
        Assert.Equal(2, reimported.TotalCount);
    }

    [Fact]
    public async Task Paths_AreUrisFromTheRootOfTheRepository()
    {
        Directory.CreateDirectory(Path.Combine(_dir, ".git"));
        var tool = Path.Combine(_dir, "tool");
        Directory.CreateDirectory(Path.Combine(tool, "C#"));
        await File.WriteAllTextAsync(Path.Combine(tool, "C#", "Größe 100%.cs"), "");
        var path = Path.Combine(_dir, "out.sarif");
        var reporter = new BettererSarifReporter(path);
        var run = new BettererRunSummary
        {
            Name = "Todos",
            Status = BettererRunStatus.Same,
            Result = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("C#/Größe 100%.cs", 1, 1, 4, "TODO")),
            BaseDirectory = tool,
        };

        reporter.ReportRun(run);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = [run] });

        var location = JsonNode.Parse(await File.ReadAllTextAsync(path))!["runs"]![0]!["results"]![0]!["locations"]![0]!["physicalLocation"]!;
        Assert.Equal("tool/C%23/Gr%C3%B6%C3%9Fe%20100%25.cs", location["artifactLocation"]!["uri"]!.GetValue<string>());

        var reimported = await BettererSarifTest.Create("x", path).RunAsync(null, new BettererRunContext());
        Assert.Equal(["tool/C#/Größe 100%.cs"], BettererFileIssuesSerializer.Instance.Deserialize(reimported.Result).Files.Keys);
    }

    [Theory]
    [InlineData(BettererRunStatus.Failed, false)]
    [InlineData(BettererRunStatus.Same, true)]
    public void FailedTest_MarksTheReportAsUnsuccessful(BettererRunStatus status, bool expected)
    {
        var path = Path.Combine(_dir, "out.sarif");
        var reporter = new BettererSarifReporter(path);
        var run = new BettererRunSummary { Name = "Analyzers", Status = status, Error = new FileNotFoundException("no report") };

        reporter.ReportRun(run);
        reporter.ReportSuite(new BettererSuiteSummary { Runs = new[] { run } });

        var invocation = JsonNode.Parse(File.ReadAllText(path))!["runs"]![0]!["invocations"]![0]!;
        Assert.Equal(expected, invocation["executionSuccessful"]!.GetValue<bool>());
        Assert.Equal(expected ? 0 : 1, invocation["toolExecutionNotifications"]!.AsArray().Count);
    }
}
