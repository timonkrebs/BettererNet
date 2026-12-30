using Xunit;

namespace BettererNet.Tests;

public sealed class BettererIssuesTests
{
    private static readonly BettererIssue Known = new("x") { File = "A.cs", Line = 14, Column = 20, Rule = "CS1" };

    public static TheoryData<BettererIssue, bool> Changes => new()
    {
        { Known with { Line = 50 }, false },
        { Known with { Column = 5 }, false }, // the code was indented
        { Known with { Level = "error" }, false },
        { Known with { File = "a.CS" }, false }, // On Windows, only some machines may see that somebody changed this.
        { new("CS1: x") { File = "A.cs", Line = 14, Column = 20 }, false }, // as version 2 of the results file has it
        { Known with { Message = "y" }, true },
        { Known with { Rule = "CS2" }, true },
        { Known with { File = "B.cs" }, true },
        { Known with { File = null }, true },
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void Issue_IsKnownByItsFileRuleAndMessage(BettererIssue issue, bool isNew) =>
        Assert.Equal(isNew ? [issue] : [], new BettererIssues([issue]).NewSince(new([Known])));

    [Fact]
    public void NewIssues_AreThoseThatWereNotThere_AndAllOfThemInTheFirstRun()
    {
        var before = new BettererIssues([new("keep") { File = "A.cs", Line = 1 }, new("gone") { File = "A.cs", Line = 2 }]);
        var now = new BettererIssues([new("added") { File = "A.cs", Line = 9 }, new("keep") { File = "A.cs", Line = 1 }]);

        Assert.Equal(["A.cs:9 added"], now.NewSince(before).Select(issue => issue.ToString()));
        Assert.Equal(["A.cs:2 gone"], before.NewSince(now).Select(issue => issue.ToString()));
        Assert.Equal(now.All, now.NewSince(null));
    }

    [Theory]
    [InlineData(new[] { 10, 20 }, new[] { 3, 11, 21 }, new[] { 3 })] // added above both
    [InlineData(new[] { 10, 20 }, new[] { 10, 15, 21 }, new[] { 15 })]
    [InlineData(new[] { 10, 20 }, new[] { 10, 20, 21 }, new[] { 21 })]
    [InlineData(new[] { 10 }, new[] { 9, 11 }, new[] { 9 })] // equally close: the old one moved down
    [InlineData(new[] { 10, 20, 30 }, new[] { 1, 12, 15, 22, 25, 32 }, new[] { 1, 15, 25 })]
    [InlineData(new[] { 100, 200 }, new[] { 1, 2, 3 }, new[] { 1 })] // the closest one of all is needed for the second
    public void OfEqualIssues_ThoseOnTheClosestLinesAreTheKnownOnes(int[] few, int[] many, int[] others)
    {
        static BettererIssues Issues(int[] lines) => new(lines.Select(line => new BettererIssue("x") { File = "A.cs", Line = line, Column = 1 }));

        var (counterparts, _) = BettererPairing.Pair(Issues(many).All, Issues(few).All);

        Assert.Equal(others, Issues(many).NewSince(Issues(few)).Select(issue => issue.Line));
        Assert.Equal(others, many.Where((_, index) => counterparts[index] < 0)); // The other way round, these were fixed.
    }

    [Fact]
    public void OfEqualIssues_TheOneInTheSameColumnIsTheKnownOne_EvenIfAnotherIsCloser()
    {
        var before = new BettererIssues([new("x") { File = "A.cs", Line = 1, Column = 1 }]);
        var now = new BettererIssues([new("x") { File = "A.cs", Line = 1, Column = 9 }, new("x") { File = "A.cs", Line = 7, Column = 1 }]);

        Assert.Equal(9, Assert.Single(now.NewSince(before)).Column);
    }

    [Fact]
    public void Issues_AreSortedByFileAndPosition()
    {
        var issues = new BettererIssues(
        [
            new("b") { File = "a.cs", Line = 10 },
            new("b") { File = "a.cs", Line = 9, Column = 11 },
            new("a") { File = "a.cs", Line = 9, Column = 11 },
            new("c") { File = "a.cs", Line = 9, Column = 2 },
            new("b") { File = "B.cs", Line = 10 },
            new("App.Order"),
        ]);

        Assert.Equal(
            ["App.Order", "B.cs:10 b", "a.cs:9:2 c", "a.cs:9:11 a", "a.cs:9:11 b", "a.cs:10 b"],
            issues.All.Select(issue => issue.ToString()));
        Assert.Equal((6, "6 issue(s)"), (issues.Size, issues.ToString()));
    }

    [Theory]
    [InlineData("A.cs", 14, 20, "CS1", "A.cs:14:20 CS1: x")]
    [InlineData("A.cs", 14, 0, "CS1", "A.cs:14 CS1: x")]
    [InlineData("A.cs", 0, 0, null, "A.cs x")]
    [InlineData(null, 0, 0, "CS1", "CS1: x")]
    [InlineData(null, 0, 0, null, "x")]
    public void Text_SaysWhereAndWhat(string? file, int line, int column, string? rule, string expected) =>
        Assert.Equal(expected, new BettererIssue("x") { File = file, Line = line, Column = column, Rule = rule }.ToString());

    [Fact]
    public void Level_IsAWarningByDefault_AndHasToExist()
    {
        Assert.Equal("warning", Known.Level);
        Assert.Equal("note", (Known with { Level = "Note" }).Level);

        var error = Assert.Throws<ArgumentException>(() => Known with { Level = "warn" });
        Assert.Equal("'warn' is not a level. Expected: none, note, warning, error.", error.Message);
    }

    // A pattern can match only spaces, which nobody can see, or half an emoji, which the results file cannot hold.
    [Fact]
    public void Message_CanBeSeenAndRecorded()
    {
        foreach (var (text, expected) in new[] { (" \t\r\n", "(blank)"), (null!, "(blank)"), ("a\uD83D", "a\uFFFD"), ("Größe 😀", "Größe 😀") })
        {
            Assert.Equal(expected, new BettererIssue(text).Message);
            Assert.Equal(expected, (Known with { Message = text }).Message);
        }
    }
}
