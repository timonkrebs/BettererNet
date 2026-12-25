using Xunit;

namespace BettererNet.Tests;

public sealed class BettererCoverageTestTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteReport(string xml)
    {
        var path = Path.Combine(_dir, "coverage.cobertura.xml");
        File.WriteAllText(path, xml);
        return path;
    }

    private static async Task<BettererFileIssues> Run(BettererTest<BettererFileIssues> test) =>
        BettererFileIssuesSerializer.Instance.Deserialize((await test.RunAsync(null, new BettererRunContext())).Result);

    [Fact]
    public async Task CountsUncoveredLinesPerFile()
    {
        var path = WriteReport("""
            <coverage>
              <packages><package name="P"><classes>
                <class name="A" filename="src/A.cs"><lines>
                  <line number="1" hits="1"/><line number="2" hits="0"/><line number="3" hits="0"/>
                </lines></class>
                <class name="B" filename="src/B.cs"><lines>
                  <line number="10" hits="5"/>
                </lines></class>
              </classes></package></packages>
            </coverage>
            """);

        var issues = await Run(BettererCoverageTest.Create("cov", path));

        Assert.Equal(2, issues.TotalCount);
        Assert.Equal(2, issues.Files["src/A.cs"].Count);
        Assert.False(issues.Files.ContainsKey("src/B.cs"));
    }

    [Fact]
    public async Task FullyCovered_IsClean()
    {
        var path = WriteReport("""
            <coverage><packages><package name="P"><classes>
              <class name="A" filename="A.cs"><lines><line number="1" hits="2"/></lines></class>
            </classes></package></packages></coverage>
            """);

        var issues = await Run(BettererCoverageTest.Create("cov", path));

        Assert.Equal(0, issues.TotalCount);
    }

    private string WriteReport(string source, string fileName) => WriteReport($"""
        <coverage><sources><source>{source}</source></sources><packages><package name="P"><classes>
          <class name="A" filename="{fileName}"><lines><line number="4" hits="0"/></lines></class>
        </classes></package></packages></coverage>
        """);

    [Fact]
    public async Task Path_IsRelativeToTheBaseDirectory_HoweverTheReportNamesIt()
    {
        var file = Path.Combine(_dir, "App", "Order.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, string.Empty);
        var root = Path.GetPathRoot(_dir)!;
        (string Source, string FileName)[] reports =
        [
            (Path.Combine(_dir, "App"), "Order.cs"), // coverlet, while only one project is covered
            (_dir, Path.Combine("App", "Order.cs")), // coverlet, as soon as there are two
            (root, file[root.Length..]), // coverlet, while only one file is covered
            (string.Empty, file), // the collector of Microsoft
        ];

        foreach (var (source, fileName) in reports)
        {
            var issues = await Run(BettererCoverageTest.Create("cov", WriteReport(source, fileName), baseDirectory: _dir));

            Assert.Equal(["App/Order.cs"], issues.Files.Keys);
        }
    }

    [Theory]
    [InlineData("/container/src/", "App/Order.cs")]
    [InlineData("", "/container/src/App/Order.cs")]
    [InlineData("", "/_/App/Order.cs")] // coverlet with DeterministicReport
    public async Task PathFromAnotherMachine_StaysAsItIs(string source, string fileName)
    {
        var issues = await Run(BettererCoverageTest.Create("cov", WriteReport(source, fileName), baseDirectory: _dir));

        Assert.Equal([fileName], issues.Files.Keys);
    }

    [Theory]
    [InlineData("<coverage><packages/></coverage>")] // nothing was measured
    [InlineData("<CoverageSession><Modules><Module><Classes><Class><FullName>A</FullName></Class></Classes></Module></Modules></CoverageSession>")] // OpenCover
    public async Task ReportWithoutCoberturaData_Fails_InsteadOfLookingFullyCovered(string xml)
    {
        var summary = await BettererCoverageTest.Create("cov", WriteReport(xml)).RunAsync(null, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Failed, summary.Status);
        Assert.Contains("coverage.cobertura.xml", summary.Error!.Message);
    }

    [Fact]
    public async Task DedupesLinesSharedAcrossClasses()
    {
        var path = WriteReport("""
            <coverage><packages><package name="P"><classes>
              <class name="A1" filename="A.cs"><lines><line number="5" hits="0"/></lines></class>
              <class name="A2" filename="A.cs"><lines><line number="5" hits="0"/></lines></class>
            </classes></package></packages></coverage>
            """);

        var issues = await Run(BettererCoverageTest.Create("cov", path));

        Assert.Equal(1, issues.TotalCount);
    }

    [Fact]
    public async Task ParsesReportWithExternalDoctype_WithoutFetchingIt()
    {
        // Real Cobertura reports often carry a SYSTEM DOCTYPE; the hardened reader must tolerate
        // it without resolving the external DTD (no network, no XXE).
        var path = WriteReport("""
            <?xml version="1.0"?>
            <!DOCTYPE coverage SYSTEM "http://cobertura.sourceforge.net/xml/coverage-04.dtd">
            <coverage><packages><package name="P"><classes>
              <class name="A" filename="A.cs"><lines><line number="1" hits="0"/></lines></class>
            </classes></package></packages></coverage>
            """);

        var issues = await Run(BettererCoverageTest.Create("cov", path));

        Assert.Equal(1, issues.TotalCount);
    }
}
