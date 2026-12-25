using Xunit;

namespace BettererNet.Tests;

public sealed class BettererCoverageTestTests : TestInDirectory
{
    // In a folder of its own, to show that relative paths in it start in the base directory.
    private const string Report = "out/coverage.cobertura.xml";

    private static readonly BettererTest Test = BettererCoverageTest.Create("coverage", Report);

    private void WriteReport(string classes, string sources = "") => Write(Report, $"""
        <coverage>{sources}<packages><package name="P"><classes>{classes}</classes></package></packages></coverage>
        """);

    private void WriteReportFor(string source, string fileName) => WriteReport(
        $"""<class name="A" filename="{fileName}"><lines><line number="4" hits="0"/></lines></class>""",
        $"<sources><source>/elsewhere/</source><source>{source}</source></sources>");

    [Fact]
    public async Task EveryUncoveredLine_IsAnIssue()
    {
        WriteReport("""
            <class name="A" filename="src/A.cs"><lines>
              <line number="1" hits="1"/><line number="2" hits="0"/><line number="3" hits="0"/>
            </lines></class>
            <class name="B" filename="src/B.cs"><lines><line number="10" hits="5"/></lines></class>
            """);

        var issues = await FindAsync(Test);

        Assert.Equal(["src/A.cs:2 Uncovered line", "src/A.cs:3 Uncovered line"], issues.Select(issue => issue.ToString()));
    }

    [Fact]
    public async Task FullyCovered_IsClean()
    {
        // A long run can hit a line more often than an int can count.
        WriteReport("""<class name="A" filename="A.cs"><lines><line number="1" hits="2"/><line number="2" hits="3000000000"/></lines></class>""");

        Assert.Empty(await FindAsync(Test));
    }

    [Fact]
    public async Task Path_IsRelativeToTheBaseDirectory_HoweverTheReportNamesIt()
    {
        var file = Write("App/Order.cs");
        var root = Path.GetPathRoot(Root)!;
        (string Source, string FileName)[] reports =
        [
            (PathOf("App"), "Order.cs"), // coverlet, while only one project is covered
            (Root, Path.Combine("App", "Order.cs")), // coverlet, as soon as there are two
            (root, file[root.Length..]), // coverlet, while only one file is covered
            (string.Empty, file), // the collector of Microsoft
            ("App", "Order.cs"), // relative
        ];

        foreach (var (source, fileName) in reports)
        {
            WriteReportFor(source, fileName);

            Assert.Equal("App/Order.cs", Assert.Single(await FindAsync(Test)).File);
        }
    }

    [Theory]
    [InlineData("/container/src/", "App/Order.cs")]
    [InlineData("", "/container/src/App/Order.cs")]
    [InlineData("", "/_/App/Order.cs")] // coverlet with DeterministicReport
    [InlineData("", @"C:\container\App\Order.cs")]
    public async Task PathFromAnotherMachine_StaysAsItIs_ExceptForTheSlashes(string source, string fileName)
    {
        WriteReportFor(source, fileName);

        Assert.Equal(fileName.Replace('\\', '/'), Assert.Single(await FindAsync(Test)).File);
    }

    [Theory]
    [InlineData("<coverage><packages/></coverage>")] // nothing was measured
    [InlineData("<CoverageSession><Modules><Module><Classes><Class><FullName>A</FullName></Class></Classes></Module></Modules></CoverageSession>")] // OpenCover
    public async Task ReportWithoutCoberturaData_Fails_InsteadOfLookingFullyCovered(string xml)
    {
        Write(Report, xml);

        var run = await RunAsync(Test);

        Assert.Equal(BettererRunStatus.Failed, run.Status);
        Assert.Contains("coverage.cobertura.xml", run.Reason);
    }

    [Fact]
    public async Task LineOfSeveralClasses_CountsOnce()
    {
        // A merged report can name the same file in several ways.
        WriteReport($"""
            <class name="A1" filename="A.cs"><lines><line number="5" hits="0"/></lines></class>
            <class name="A2" filename="A.cs"><lines><line number="5" hits="0"/></lines></class>
            <class name="A3" filename="{PathOf("A.cs")}"><lines><line number="5" hits="0"/></lines></class>
            """);

        Assert.Equal("A.cs:5 Uncovered line", Assert.Single(await FindAsync(Test)).ToString());
    }

    // It is not on the disk. Where its path starts depends on how many projects are covered, and on the machine.
    [Fact]
    public async Task GeneratedCode_IsLeftOut()
    {
        WriteReport("""
            <class name="A" filename="App/myobj/A.cs"><lines><line number="1" hits="0"/></lines></class>
            <class name="B" filename="App/obj/Debug/net10.0/B.g.cs"><lines><line number="1" hits="0"/></lines></class>
            <class name="C" filename="obj\Debug\net10.0\C.g.cs"><lines><line number="1" hits="0"/></lines></class>
            """);

        Assert.Equal("App/myobj/A.cs", Assert.Single(await FindAsync(Test)).File);
    }

    [Fact]
    public async Task ExternalDoctype_IsNotFetched()
    {
        // Reports often refer to a DTD on a server. This one does not exist.
        Write(Report, """
            <?xml version="1.0"?>
            <!DOCTYPE coverage SYSTEM "http://cobertura.invalid/xml/coverage-04.dtd">
            <coverage><packages><package name="P"><classes>
              <class name="A" filename="A.cs"><lines><line number="1" hits="0"/></lines></class>
            </classes></package></packages></coverage>
            """);

        Assert.Single(await FindAsync(Test));
    }
}
