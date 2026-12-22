using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRegexTestTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void WriteFile(string name, string content) => File.WriteAllText(Path.Combine(_dir, name), content);

    private static async Task<BettererFileIssues> Run(BettererTest<BettererFileIssues> test) =>
        BettererFileIssuesSerializer.Instance.Deserialize((await test.RunAsync(null, new BettererRunContext())).Result);

    [Fact]
    public async Task CountsMatchesPerFile()
    {
        WriteFile("a.cs", "// TODO one\nvar x = 1; // TODO two\n");
        WriteFile("b.cs", "clean\n");

        var issues = await Run(BettererRegexTest.Create("todos", "TODO", new[] { "**/*.cs" }, baseDirectory: _dir));

        Assert.Equal(2, issues.TotalCount);
        Assert.Equal(2, issues.Files["a.cs"].Count);
        Assert.False(issues.Files.ContainsKey("b.cs"));
    }

    [Fact]
    public async Task ReportsLineAndColumn()
    {
        WriteFile("a.cs", "line1\n  TODO here\n");

        var issues = await Run(BettererRegexTest.Create("todos", "TODO", new[] { "**/*.cs" }, baseDirectory: _dir));

        var issue = Assert.Single(issues.Files["a.cs"]);
        Assert.Equal(2, issue.Line);
        Assert.Equal(3, issue.Column);
    }

    [Theory]
    [InlineData("TODO.*")] // in .NET, `.` matches \r
    [InlineData("(?m)TODO$")] // and `$` does not match before it
    [InlineData(@"\{[^}]*\}")] // a match over several lines
    public async Task Results_AreTheSame_ForCrlfAndLf(string pattern)
    {
        // Git checks out CRLF on Windows and LF on Linux, but both share the baseline.
        const string content = "class A\n{\n    // TODO one\n    // TODO\n}\n";
        var test = BettererRegexTest.Create("todos", pattern, new[] { "**/*.cs" }, baseDirectory: _dir);

        WriteFile("a.cs", content);
        var lf = await test.RunAsync(null, new BettererRunContext());
        WriteFile("a.cs", content.Replace("\n", "\r\n"));
        var crlf = await test.RunAsync(null, new BettererRunContext());

        Assert.NotEqual("{}", lf.Result.ToJsonString());
        Assert.Equal(lf.Result.ToJsonString(), crlf.Result.ToJsonString());
    }

    [Theory]
    [InlineData(@"\r\n")]
    [InlineData("\r\n")]
    [InlineData(@"\x0D\n")]
    [InlineData(@"\x0d\n")]
    [InlineData(@"\u000D\n")]
    [InlineData(@"\cM\n")]
    [InlineData(@"\015\n")]
    [InlineData(@"\15\n")]
    public async Task PatternWithACarriageReturn_SeesTheFileAsItIs(string pattern)
    {
        WriteFile("a.cs", "one\r\ntwo\nthree\r\n");

        var issues = await Run(BettererRegexTest.Create("crlf", pattern, new[] { "**/*.cs" }, baseDirectory: _dir));

        Assert.Equal(2, issues.TotalCount);
    }

    [Fact]
    public async Task RespectsGlobIncludes()
    {
        WriteFile("a.cs", "TODO\n");
        WriteFile("a.txt", "TODO\n");

        var issues = await Run(BettererRegexTest.Create("todos", "TODO", new[] { "**/*.cs" }, baseDirectory: _dir));

        Assert.Equal(1, issues.TotalCount);
    }

    [Fact]
    public async Task RespectsGlobExcludes()
    {
        WriteFile("a.cs", "TODO\n");
        Directory.CreateDirectory(Path.Combine(_dir, "obj"));
        File.WriteAllText(Path.Combine(_dir, "obj", "generated.cs"), "TODO\n");

        var issues = await Run(BettererRegexTest.Create(
            "todos", "TODO", new[] { "**/*.cs" }, new[] { "**/obj/**" }, baseDirectory: _dir));

        Assert.Equal(1, issues.TotalCount);
    }

    [Fact]
    public async Task NoFileToScan_Fails_InsteadOfLookingClean()
    {
        WriteFile("a.txt", "TODO\n");

        var summary = await BettererRegexTest.Create("todos", "TODO", new[] { "**/*.cs" }, baseDirectory: _dir)
            .RunAsync(null, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Failed, summary.Status);
        Assert.Contains("**/*.cs", summary.Error!.Message);
    }

    [Fact]
    public async Task NoMatches_IsClean()
    {
        WriteFile("a.cs", "nothing to see here\n");

        var issues = await Run(BettererRegexTest.Create("todos", "TODO", new[] { "**/*.cs" }, baseDirectory: _dir));

        Assert.Equal(0, issues.TotalCount);
    }
}
