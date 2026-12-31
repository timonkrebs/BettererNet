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
        Assert.Equal(isNew ? [issue] : [], new BettererIssues([issue]).ChangesSince(new([Known])).New);

    [Fact]
    public void NewIssues_AreThoseThatWereNotThere_AndAllOfThemInTheFirstRun()
    {
        var before = new BettererIssues([new("keep") { File = "A.cs", Line = 1 }, new("gone") { File = "A.cs", Line = 2 }]);
        var now = new BettererIssues([new("added") { File = "A.cs", Line = 9 }, new("keep") { File = "A.cs", Line = 1 }]);

        Assert.Equal(["A.cs:9 added"], now.ChangesSince(before).New.Select(issue => issue.ToString()));
        Assert.Equal(["A.cs:2 gone"], before.ChangesSince(now).New.Select(issue => issue.ToString()));
        Assert.Equal(now.All, now.ChangesSince(null).New);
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

        Assert.Equal(others, Issues(many).ChangesSince(Issues(few)).New.Select(issue => issue.Line));
        Assert.Equal(others, many.Where((_, index) => counterparts[index] < 0)); // The other way round, these were fixed.
    }

    [Fact]
    public void OfEqualIssues_TheOneInTheSameColumnIsTheKnownOne_EvenIfAnotherIsCloser()
    {
        var before = new BettererIssues([new("x") { File = "A.cs", Line = 1, Column = 1 }]);
        var now = new BettererIssues([new("x") { File = "A.cs", Line = 1, Column = 9 }, new("x") { File = "A.cs", Line = 7, Column = 1 }]);

        Assert.Equal(9, Assert.Single(now.ChangesSince(before).New).Column);
    }

    private const string Complexity = "Refactor this method to reduce its Cognitive Complexity from {0} to the 10 allowed.";
    private const string Cyclomatic = "'M' has a cyclomatic complexity of '{0}'. Rewrite or refactor the code to decrease its complexity below '26'.";
    private const string Maintainability = "'T' has a maintainability index of '{0}'. Rewrite or refactor the code to increase its maintainability index (MI) above '19'.";
    private const string Coupling = "'T' is coupled with '{0}' different types from '{1}' different namespaces. Rewrite or refactor the code to decrease its class coupling below '96'.";

    // Most of the messages are from SonarAnalyzer, the .NET analyzers and Checkstyle.
    [Theory]
    [InlineData("This branch duplicates the one on line {0}.", "7", "8", "Same")]
    [InlineData("This branch duplicates the one on line {0}.", "8", "7", "Same")]
    [InlineData("Line {0}, column {1} says the same.", "7 3", "12 5", "Same")]
    [InlineData(Complexity, "14", "12", "Better")]
    [InlineData(Complexity, "14", "15", "Worse")]
    [InlineData(Cyclomatic, "27", "26", "Better")]
    [InlineData(Cyclomatic, "26", "27", "Worse")]
    [InlineData(Maintainability, "15", "18", "Better")] // here, more is better
    [InlineData(Maintainability, "18", "15", "Worse")]
    [InlineData(Maintainability, "19", "18", "Worse")]
    [InlineData(Coupling, "99 14", "97 13", "Better")]
    [InlineData(Coupling, "97 13", "97 14", "Worse")]
    [InlineData(Coupling, "97 13", "96 14", "Worse")] // one is better, but the other one is worse
    [InlineData("Define a constant instead of using this literal 'HTTP 404' {0} times.", "5", "4", "Better")]
    [InlineData("Define a constant instead of using this literal 'HTTP 404' {0} times.", "5", "6", "Worse")]
    [InlineData("Define a constant instead of using this literal '{0}' {1} times.", "# 5", "# 4", "Better")]
    [InlineData("Define a constant instead of using this literal '{0}' {1} times.", "# 5", "1 6", "Worse")] // another literal
    [InlineData("Define a constant instead of using this literal '{0}' {1} times.", "9 5", "# 4", "Worse")]
    [InlineData("Line is longer than 100 characters (found {0}).", "120", "110.5", "Better")]
    [InlineData("Line is longer than 100 characters (found {0}).", "120", "121", "Worse")]
    [InlineData("File length is {0} lines (max allowed is 2,000).", "3,100", "2,900", "Better")]
    [InlineData("File length is {0} lines (max allowed is 2,000).", "2,900", "3,100", "Worse")]
    [InlineData("File length is {0} lines (max allowed is 500).", "1,100", "900", "Better")]
    [InlineData("Magic numbers: {0}.", "4,12", "5,2", "Worse")] // two numbers, and one is worse
    [InlineData("Method has {0} parameters, which is greater than the {1} authorized.", "9 7", "9 5", "Better")] // the project allows fewer now
    [InlineData("This file is too long: {0}.", "1200", "1100", "Better")]
    [InlineData("Replace version {0}.", "9.0.1", "8.0.1", "Worse")] // This is no number,
    [InlineData("Rename Order{0}.", "2", "1", "Worse")] // and neither is this,
    [InlineData("Rename the {0}D view.", "3", "2", "Worse")] // or this.
    public void NumberInTheMessageOfARule_CanChange_IfItDoesNotGetWorse(string message, string before, string now, string status)
    {
        Assert.Equal(status, Compare("S1"));
        Assert.Equal("Worse", Compare(null)); // The text that a pattern matches is no measurement.

        string Compare(string? rule) => BettererJudge.Judge(new("t", _ => 0), Issues(now, rule), Issues(before, rule), new() { BaseDirectory = "." }).Status.ToString();

        BettererIssues Issues(string numbers, string? rule) => new([Known with { Rule = rule, Message = string.Format(message, numbers.Split(' ')) }]);
    }

    [Theory]
    [InlineData("S1192", "S1192", null, "Better")]
    [InlineData(null, "S1192", "S1192: ", "Better")] // The baseline is from a version that wrote the rule into the message.
    [InlineData("CWE-89", "CWE-79", null, "Worse")] // another rule
    public void NumberInTheNameOfARule_IsNoMeasurement(string? ruleBefore, string rule, string? prefixBefore, string status)
    {
        var before = new BettererIssues([Known with { Rule = ruleBefore, Message = $"{prefixBefore}Used 5 times." }]);
        var now = new BettererIssues([Known with { Rule = rule, Message = "Used 4 times." }]);

        Assert.Equal(status, BettererJudge.Judge(new("t", _ => 0), now, before, new() { BaseDirectory = "." }).Status.ToString());
    }

    // Each issue is a line and a number.
    [Theory]
    [InlineData("10 14, 50 20", "10 12, 50 21", "50 21")]
    [InlineData("10 14, 50 20", "10 15, 50 18", "10 15")]
    [InlineData("10 14, 50 14", "10 15, 50 14", "10 15")]
    [InlineData("10 14, 50 20", "10 15", "10 15")] // That the other one is gone does not make up for this one.
    [InlineData("10 14, 50 20", "10 20", "")] // The first one is gone, and the second one moved up.
    [InlineData("10 14, 20 20", "20 13, 30 19", "")] // Both moved down.
    [InlineData("10 14", "9 13, 11 12", "9 13")]
    [InlineData("80 12", "99 13, 160 11", "99 13, 160 11")] // One got worse, and the other one is new.
    public void OfIssuesWithNumbers_TheClosestIsTheKnownOne_IfItDidNotGetWorse(string before, string now, string expected)
    {
        Assert.Equal(Issues(expected).All, Issues(now).ChangesSince(Issues(before)).New);
        Assert.Equal(Issues(expected, column: 9).All, Issues(now, column: 9).ChangesSince(Issues(before)).New); // indented

        static BettererIssues Issues(string issues, int column = 5) => new(
            from issue in issues.Split(", ", StringSplitOptions.RemoveEmptyEntries)
            let numbers = issue.Split(' ')
            select Known with { Line = int.Parse(numbers[0]), Column = column, Message = string.Format(Complexity, numbers[1]) });
    }

    // Nobody knows which method is which, but this has to hold in any case.
    [Fact]
    public void Numbers_CannotGrow_AsLongAsNothingIsNew()
    {
        var random = new Random(1);
        var passed = 0;
        for (var i = 0; i < 5000; i++)
        {
            var (before, now) = (Numbers(), Numbers());
            if (Issues(now).ChangesSince(Issues(before)).New.Count == 0)
            {
                passed++;
                Assert.True(now.Length <= before.Length);
                Assert.All(now.OrderDescending().Zip(before.OrderDescending()), pair => Assert.True(pair.First <= pair.Second));
            }
        }

        Assert.InRange(passed, 500, 4500);

        int[] Numbers() => [.. Enumerable.Range(0, random.Next(5)).Select(_ => random.Next(11, 20))];

        BettererIssues Issues(int[] numbers) => new(numbers.Select(number =>
            Known with { Line = random.Next(1, 100), Message = string.Format(Complexity, number) }));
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
