using System.Text.RegularExpressions;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRegexTestTests : TestInDirectory
{
    [Fact]
    public async Task EveryMatch_IsAnIssue_WithItsPlace()
    {
        Write("a.cs", "// TODO one\nvar x = 1; // TODO two\n");
        Write("b.cs", "clean\n");
        Write("c.cs", "line1\n  TODO here\n");
        Write("d.txt", "TODO\n");

        var issues = await FindAsync(BettererRegexTest.Create("todos", "TODO", ["**/*.cs"]));

        Assert.Equal(["a.cs:1:4 TODO", "a.cs:2:15 TODO", "c.cs:2:3 TODO"], issues.Select(issue => issue.ToString()));
    }

    [Theory]
    [InlineData(RegexOptions.None)]
    [InlineData(RegexOptions.RightToLeft)]
    public async Task Place_IsRight_WhereverTheMatchIs(RegexOptions options)
    {
        Write("a.cs", "ab b\n\n\nb\n ab");

        var issues = await FindAsync(BettererRegexTest.Create("places", @"b|\n", ["a.cs"], options: options));

        Assert.Equal(
            ["1:2 b", "1:4 b", "1:5 (blank)", "2:1 (blank)", "3:1 (blank)", "4:1 b", "4:2 (blank)", "5:3 b"],
            issues.Select(issue => $"{issue.Line}:{issue.Column} {issue.Text}"));
    }

    [Fact]
    public async Task NoMatches_IsClean()
    {
        Write("a.cs", "nothing to see here\n");

        Assert.Empty(await FindAsync(BettererRegexTest.Create("todos", "TODO", ["**/*.cs"])));
    }

    [Fact]
    public async Task NoFileToSearch_Fails_InsteadOfLookingClean()
    {
        Write("a.txt", "TODO\n");

        var run = await RunAsync(BettererRegexTest.Create("todos", "TODO", ["**/*.cs"]));

        Assert.Equal(BettererRunStatus.Failed, run.Status);
        Assert.Contains("**/*.cs", run.Reason);
    }

    [Theory]
    [InlineData("TODO.*")] // in .NET, `.` matches \r
    [InlineData("(?m)TODO$")] // and `$` does not match before it
    [InlineData(@"\{[^}]*\}")] // a match over several lines
    public async Task Results_AreTheSame_ForCrlfAndLf(string pattern)
    {
        // Git checks out CRLF on Windows and LF on Linux, but both share the results.
        const string content = "class A\n{\n    // TODO one\n    // TODO\n}\n";
        var test = BettererRegexTest.Create("todos", pattern, ["**/*.cs"]);

        Write("a.cs", content);
        var lf = await FindAsync(test);
        Write("a.cs", content.Replace("\n", "\r\n"));
        var crlf = await FindAsync(test);

        Assert.NotEmpty(lf);
        Assert.Equal(lf, crlf);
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
        Write("a.cs", "one\r\ntwo\nthree\r\n");

        var issues = await FindAsync(BettererRegexTest.Create("crlf", pattern, ["**/*.cs"]));

        Assert.Equal([1, 3], issues.Select(issue => issue.Line));
    }

    // A new clone has no build output, so its results must not depend on it.
    [Fact]
    public async Task Excludes_AreLeftOut_AndBuildOutputAlways()
    {
        foreach (var name in (string[])["a.cs", "App/bin/b.cs", "obj/c.cs", "Generated/d.cs"])
        {
            Write(name, "TODO\n");
        }

        Assert.Equal(["Generated/d.cs", "a.cs"], await FindFilesAsync(null));
        Assert.Equal(["a.cs"], await FindFilesAsync(["Generated/**"]));

        async Task<IEnumerable<string?>> FindFilesAsync(string[]? excludes) =>
            (await FindAsync(BettererRegexTest.Create("todos", "TODO", ["**/*.cs"], excludes))).Select(issue => issue.File);
    }

    [Theory]
    [InlineData(".", "src", "src/App/a.cs")]
    [InlineData("tests", "../src", "../src/App/a.cs")] // a test project that checks the code next to it
    public async Task Directory_IsWhereTheGlobsStart_ButPathsStartInTheBaseDirectory(string baseDirectory, string directory, string expected)
    {
        Write("src/App/a.cs", "todo\n");
        Write("tests/App/b.cs", "todo\n");
        var test = BettererRegexTest.Create("todos", "TODO", ["App/*.cs"], directory: directory, options: RegexOptions.IgnoreCase);

        var runs = await BettererRunner.RunAsync([test], ResultsPath, new() { BaseDirectory = PathOf(baseDirectory), IsReadOnly = true });

        Assert.Equal(expected, Assert.Single(((BettererIssues)runs[0].Result!).All).File);
    }

    [Fact]
    public async Task LongMatch_BecomesOneShortLine()
    {
        Write("a.cs", $"  /* one\r\n\t two   three {new string('x', 100)} */");

        var issue = Assert.Single(await FindAsync(BettererRegexTest.Create("comments", @"\s*/\*[^*]*\*/", ["**/*.cs"])));

        Assert.Equal($"/* one two three {new string('x', 60)}...", issue.Message);
    }

    // The message is all that tells two issues of a file apart, and an empty one looks like a mistake.
    [Fact]
    public async Task MatchOfSpacesOnly_IsCalledBlank()
    {
        Write("a.cs", "var x = 1;  \nvar y = 2;\n");

        var issue = Assert.Single(await FindAsync(BettererRegexTest.Create("trailing", "(?m) +$", ["**/*.cs"])));

        Assert.Equal("a.cs:1:11 (blank)", issue.ToString());
    }

    [Theory]
    [InlineData(@"[^\x00-\x7F]")] // matches each half of the emoji
    [InlineData("TODO.*")] // is too long, and the cut goes through the emoji
    public async Task HalfAnEmoji_CanBeRecorded_AndIsRecognized(string pattern)
    {
        Write("a.cs", $"// TODO {new string('x', 71)}\U0001F600 done\n");
        var test = BettererRegexTest.Create("emoji", pattern, ["**/*.cs"]);

        Assert.Equal(BettererRunStatus.New, (await RunAsync(test)).Status);
        Assert.Equal(BettererRunStatus.Same, (await RunAsync(test)).Status);
    }

    [Fact]
    public async Task PatternThatBacktracksTooMuch_Fails_InsteadOfHanging()
    {
        Write("a.cs", $"{new string('a', 100)}!");

        var run = await RunAsync(BettererRegexTest.Create("slow", "^(a|aa)+$", ["**/*.cs"]));

        Assert.IsType<RegexMatchTimeoutException>(run.Error);
    }
}
