using Xunit;

namespace BettererNet.Tests;

public sealed class BettererResultsMergeTests : TestInDirectory
{
    [Theory]
    [InlineData(70.0, 80.0, 90.0, 90.0)] // both went up: 90 is better if bigger is better, and accepted as worse otherwise
    [InlineData(10.0, 9.5, 2.5, 2.5)] // both went down
    [InlineData(80.0, 80.0, 90.0, 90.0)] // only one side changed
    [InlineData(5.0, 3.0, 8.0, 5.0)] // opposite directions: the file does not say which one is better
    [InlineData(null, 5.0, 3.0, 3.0)] // both added the test
    [InlineData(null, 5.0, null, 5.0)]
    [InlineData(5.0, 5.0, null, null)] // one side removed the test
    [InlineData(5.0, 3.0, null, 3.0)] // one side removed it, but the other one still improves it
    public void Numbers_TakeTheOneFurtherFromTheBase(double? origin, double? ours, double? theirs, double? expected)
    {
        Assert.Equal(expected, NumberIn(BettererResultsMerge.Merge(Number(ours), Number(theirs), Number(origin))));
        Assert.Equal(expected, NumberIn(BettererResultsMerge.Merge(Number(theirs), Number(ours), Number(origin))));
    }

    [Theory]
    [InlineData(3.0, 5.0, 3.0)]
    [InlineData(9.5, 2.5, 2.5)]
    [InlineData(2.0, null, 2.0)] // only one side has the test
    [InlineData(null, 2.0, 2.0)]
    public void Numbers_WithoutABase_TakeTheSmallerOne(double? ours, double? theirs, double expected) =>
        Assert.Equal(expected, NumberIn(BettererResultsMerge.Merge(Number(ours), Number(theirs))));

    private static Dictionary<string, BettererResult> Number(double? number) => number is null ? [] : new() { ["t"] = new BettererNumber(number.Value) };

    private static double? NumberIn(IReadOnlyDictionary<string, BettererResult> results) => (results.GetValueOrDefault("t") as BettererNumber)?.Value;

    // The base, ours, theirs, and what a merge makes of them. Issues look as BettererIssue.ToString writes them.
    [Theory]
    [InlineData( // what either side fixed is gone, and what moved is where it is now
        "a.cs:1 TODO, a.cs:5 TODO, a.cs:9 TODO, a.cs:12 FIXME, b.cs:1 TODO, c.cs:3 TODO",
        "a.cs:4 TODO, a.cs:8 TODO, a.cs:11 FIXME, b.cs:1 TODO, c.cs:3 TODO", // fixed the first
        "a.cs:1 TODO, a.cs:5 TODO, a.cs:11 FIXME, c.cs:7 TODO", // fixed the last, and b.cs
        "a.cs:4 TODO, a.cs:11 FIXME, c.cs:7 TODO")]
    [InlineData( // what both fixed counts once
        "a.cs:1 TODO, a.cs:5 TODO, a.cs:9 FIXME, a.cs:12 HACK",
        "a.cs:4 TODO, a.cs:10 HACK",
        "a.cs:4 TODO, a.cs:8 FIXME",
        "a.cs:4 TODO")]
    [InlineData( // a file without issues is not listed
        "a.cs:1 TODO, a.cs:5 FIXME",
        "a.cs:5 FIXME",
        "a.cs:1 TODO",
        "")]
    [InlineData( // both indented the code, one of them more than the other
        "a.cs:1:1 TODO, a.cs:2:1 FIXME, a.cs:3:1 HACK",
        "a.cs:1:5 TODO, a.cs:2:5 HACK",
        "a.cs:1:9 TODO, a.cs:2:9 FIXME",
        "a.cs:1:5 TODO")]
    [InlineData( // what either side added is there
        "a.cs:1 TODO",
        "a.cs:1 TODO, a.cs:5 TODO, new.cs:1 TODO",
        "a.cs:1 TODO, a.cs:90 TODO, new.cs:7 FIXME",
        "a.cs:1 TODO, a.cs:5 TODO, a.cs:90 TODO, new.cs:1 TODO, new.cs:7 FIXME")]
    [InlineData( // both added the same, which git merges without a conflict
        "a.cs:1 TODO, a.cs:9 HACK",
        "a.cs:1 TODO, a.cs:5 TODO, a.cs:10 HACK",
        "a.cs:1 TODO, a.cs:5 TODO",
        "a.cs:1 TODO, a.cs:5 TODO")]
    [InlineData( // one added four lines on top, which moved the old issue to the line where the other one added a new issue
        "a.cs:5 TODO",
        "a.cs:9 TODO",
        "a.cs:5 TODO, a.cs:9 TODO",
        "a.cs:9 TODO, a.cs:9 TODO")]
    [InlineData( // such a merge on one side does not hide the second issue in the next merge
        "",
        "a.cs:9 TODO",
        "a.cs:9 TODO, a.cs:9 TODO",
        "a.cs:9 TODO, a.cs:9 TODO")]
    [InlineData( // one fixed the old issues, which on the other side are the one in the same column and the one below
        "a.cs:1:1 TODO, b.cs:10 TODO",
        "a.cs:1:9 TODO, a.cs:7:1 TODO, b.cs:9 TODO, b.cs:11 TODO",
        "",
        "a.cs:1:9 TODO, b.cs:9 TODO")]
    [InlineData( // one side only renamed a file
        "a.cs:1 TODO",
        "a.cs:1 TODO",
        "b.cs:1 TODO",
        "b.cs:1 TODO")]
    [InlineData( // one side renamed a file, and the other one fixed an issue in it, or added one
        "a.cs:1 TODO, a.cs:5 TODO, a.cs:9 TODO, b.cs:1 TODO",
        "x/a.cs:1 TODO, x/a.cs:5 TODO, x/a.cs:9 TODO, c.cs:1 TODO",
        "a.cs:1 TODO, a.cs:5 TODO, b.cs:1 TODO, b.cs:7 HACK",
        "c.cs:1 TODO, c.cs:7 HACK, x/a.cs:1 TODO, x/a.cs:5 TODO")]
    [InlineData( // both recorded the new name
        "a.cs:1 TODO, a.cs:5 TODO, a.cs:9 TODO",
        "b.cs:1 TODO, b.cs:5 TODO, b.cs:9 TODO",
        "b.cs:1 TODO, b.cs:5 TODO",
        "b.cs:1 TODO, b.cs:5 TODO")]
    [InlineData( // names
        "App.A, App.B, App.C",
        "App.B, App.C, App.X",
        "App.A, App.C, App.X, App.Y",
        "App.C, App.X, App.Y")]
    [InlineData( // a test without issues, which gets some on both sides
        "",
        "a.cs:1 TODO, App.A, App.B",
        "b.cs:1 TODO, App.B, App.C",
        "App.A, App.B, App.C, a.cs:1 TODO, b.cs:1 TODO")]
    [InlineData( // without a base, what only one side has counts as fixed
        null,
        "a.cs:1 TODO, a.cs:2 FIXME, b.cs:3 TODO, App.X, App.Y",
        "a.cs:7 FIXME, a.cs:8 HACK, App.Y, App.Z",
        "App.Y, a.cs:2 FIXME")]
    public void Issues_LoseWhatEitherSideFixed_AndKeepWhatEitherSideAdded(string? origin, string ours, string theirs, string expected)
    {
        Assert.Equal(expected, string.Join(", ", Merge(ours, theirs)));

        // The other branch can be the current one. That changes at most where an issue is.
        Assert.Equal(WithoutPositions(Merge(ours, theirs)), WithoutPositions(Merge(theirs, ours)));

        IReadOnlyList<BettererIssue> Merge(string left, string right) =>
            ((BettererIssues)BettererResultsMerge.Merge(Results(left), Results(right), origin is null ? null : Results(origin))["t"]).All;

        static Dictionary<string, BettererResult> Results(string issues) => new() { ["t"] = Issues(issues) };

        static IEnumerable<string> WithoutPositions(IEnumerable<BettererIssue> issues) => issues.Select(issue => $"{issue.File} {issue.Text}").Order();
    }

    // Git asks somebody to choose a name if both branches renamed a file. Whichever it is, the next run recognizes the file.
    [Theory]
    [InlineData("b.cs", "c.cs")]
    [InlineData("A.cs", "a.cs")]
    [InlineData("A.cs", "a.CS")]
    public void FileWithTwoNames_LosesWhatEitherSideFixed_AndKeepsWhatWasAdded_WithTheNameInOurs(string ours, string theirs)
    {
        const string origin = "a.cs:1 TODO, a.cs:5 FIXME, a.cs:9 HACK";
        var (left, right) = ($"{ours}:1 TODO, {ours}:5 FIXME, {ours}:12 XXX", $"{theirs}:4 FIXME, {theirs}:8 HACK, {theirs}:12 XXX, {theirs}:20 NOTE");

        Assert.Equal([$"{ours}:4 FIXME", $"{ours}:12 XXX", $"{ours}:20 NOTE"], Merge(left, right));
        Assert.Equal([$"{theirs}:4 FIXME", $"{theirs}:12 XXX", $"{theirs}:20 NOTE"], Merge(right, left));

        static IEnumerable<string> Merge(string ours, string theirs) =>
            ((BettererIssues)BettererResultsMerge.Merge(Results(ours), Results(theirs), Results(origin))["t"]).All.Select(issue => issue.ToString());

        static Dictionary<string, BettererResult> Results(string issues) => new() { ["t"] = Issues(issues) };
    }

    private static BettererIssues Issues(string issues) => new(
        issues.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(issue => issue.Split(':', ' ') switch
        {
            [var file, var line, var column, var message] => new BettererIssue(message) { File = file, Line = int.Parse(line), Column = int.Parse(column) },
            [var file, var line, var message] => new BettererIssue(message) { File = file, Line = int.Parse(line) },
            _ => new BettererIssue(issue),
        }));

    [Fact]
    public void LineOfOtherCode_ThatMovedOnBothSides_DoesNotDoubleTheIssue()
    {
        var merged = BettererResultsMerge.Merge(Results(8), Results(9), Results(7));

        Assert.Equal("a.cs:20 S1871: Same as on line 8.", Assert.Single(((BettererIssues)merged["t"]).All).ToString());

        static Dictionary<string, BettererResult> Results(int line) =>
            new() { ["t"] = new BettererIssues([new($"Same as on line {line}.") { File = "a.cs", Line = 20, Rule = "S1871" }]) };
    }

    // A method with its line and its complexity, of which 10 is allowed: in the base, on the two sides, and in the merge.
    [Theory]
    [InlineData("5 14", "5 12", "5 14", "12")]
    [InlineData("5 14", "5 12", "9 14", "12")] // One side simplified it, and the other one moved it.
    [InlineData("5 14", "5 12", "5 11", "11")]
    [InlineData("5 14", "5 12", "", "")] // One side simplified it, and the other one fixed it.
    [InlineData("5 14", "5 15", "5 14", "15")] // Somebody accepted that with --update.
    [InlineData("5 14, 50 20", "5 12, 50 20", "5 14, 50 17", "12, 17")]
    [InlineData(null, "5 14", "5 12", "12")] // Without a base, the smaller number wins.
    [InlineData(null, "5 14, 50 20", "5 12, 50 21", "12, 20")]
    [InlineData(null, "5 14", "", "")]
    public void BetterNumberInAMessage_IsNotLost(string? origin, string ours, string theirs, string expected)
    {
        Assert.Equal(expected, Merge(Issues(ours), Issues(theirs)));
        Assert.Equal(expected, Merge(Issues(theirs), Issues(ours)));

        string Merge(BettererIssues left, BettererIssues right)
        {
            var merged = BettererResultsMerge.Merge(Results(left), Results(right), origin is null ? null : Results(Issues(origin)));
            return string.Join(", ", ((BettererIssues)merged["t"]).All.Select(issue => issue.Message.Split(' ')[1]));
        }

        static Dictionary<string, BettererResult> Results(BettererResult result) => new() { ["t"] = result };

        static BettererIssues Issues(string methods) => new(
            from method in methods.Split(", ", StringSplitOptions.RemoveEmptyEntries)
            let numbers = method.Split(' ')
            select new BettererIssue($"from {numbers[1]} to the 10 allowed.") { File = "a.cs", Line = int.Parse(numbers[0]), Rule = "S3776" });
    }

    [Fact]
    public void Test_ThatFindsSomethingElseNow_TakesTheResultOfTheSideThatChangedIt()
    {
        BettererResult number = new BettererNumber(5), other = new BettererNumber(4), issues = Issues("a.cs:1 TODO");

        Assert.Same(issues, Merge(number, issues, number));
        Assert.Same(issues, Merge(number, number, issues));
        Assert.Same(issues, Merge(number, issues, other)); // the next run tells whether that was right

        static BettererResult Merge(params BettererResult[] results)
        {
            var files = results.Select(result => new Dictionary<string, BettererResult> { ["t"] = result }).ToList();
            return BettererResultsMerge.Merge(files[1], files[2], files[0])["t"];
        }
    }

    [Fact]
    public void RemovedTest_StaysRemoved_IfTheOtherBranchOnlyUpdatedTheFile()
    {
        // Version 2 has the rule in the message.
        var origin = new Dictionary<string, BettererResult> { ["t"] = new BettererIssues([new("WHITESPACE: Bad.") { File = "a.cs", Line = 3 }]) };
        var updated = new Dictionary<string, BettererResult> { ["t"] = new BettererIssues([new("Bad.") { File = "a.cs", Line = 3, Rule = "WHITESPACE" }]) };
        var removed = new Dictionary<string, BettererResult>();

        Assert.Empty(BettererResultsMerge.Merge(removed, updated, origin));
        Assert.Empty(BettererResultsMerge.Merge(updated, removed, origin));
    }

    [Fact]
    public async Task Command_MergesVersion2WithVersion3()
    {
        // Theirs has not updated BettererNet yet. It added b.cs, fixed CS8603 and measured the custom result again.
        Write("base", """
            { "version": 2, "results": {
              "custom": { "total": 5 },
              "No warnings": { "a.cs": [
                { "column": 9, "hash": "0", "length": 4, "line": 20, "message": "CS8602: Dereference of a possibly null reference." },
                { "column": 9, "hash": "1", "length": 4, "line": 30, "message": "CS8603: Possible null reference return." } ] } } }
            """);
        Write("ours", """
            { "version": "3", "results": {
              "Coverage": 71.5,
              "custom": {"total":5},
              "No warnings": { "a.cs": [
                { "line": 22, "column": 9, "rule": "CS8602", "message": "Dereference of a possibly null reference." },
                { "line": 32, "column": 9, "rule": "CS8603", "message": "Possible null reference return." } ] } } }
            """);
        Write("theirs", """
            { "version": 2, "results": {
              "custom": { "total": 4 },
              "No warnings": {
                "a.cs": [ { "column": 9, "hash": "0", "length": 4, "line": 20, "message": "CS8602: Dereference of a possibly null reference." } ],
                "b.cs": [ { "column": 1, "hash": "2", "length": 4, "line": 7, "message": "CS8601: Possible null reference assignment." } ] } } }
            """);

        Assert.Equal(0, await MergeAsync("base", "ours", "theirs"));

        Assert.Equal(
            """
            {
              "version": "3",
              "results": {
                "Coverage": 71.5,
                "No warnings": {
                  "a.cs": [
                    { "line": 22, "column": 9, "rule": "CS8602", "message": "Dereference of a possibly null reference." }
                  ],
                  "b.cs": [
                    { "line": 7, "column": 1, "message": "CS8601: Possible null reference assignment." }
                  ]
                },
                "custom": {"total":4}
              }
            }

            """.ReplaceLineEndings("\n"),
            File.ReadAllText(PathOf("ours")));
    }

    [Theory]
    [InlineData("a.cs:1 TODO", "ours", "theirs")]
    [InlineData("a.cs:1 TODO, b.cs:1 TODO, c.cs:1 TODO", "empty", "ours", "theirs")] // git does that for a file that is new on both sides
    public async Task Command_WritesTheMergedResultsToOurs(string expected, params string[] files)
    {
        Write("empty");
        BettererResultsFile.Write(PathOf("ours"), new Dictionary<string, BettererResult> { ["t"] = Issues("a.cs:1 TODO, b.cs:1 TODO") });
        BettererResultsFile.Write(PathOf("theirs"), new Dictionary<string, BettererResult> { ["t"] = Issues("a.cs:1 TODO, c.cs:1 TODO") });
        var theirs = File.ReadAllText(PathOf("theirs"));

        Assert.Equal(0, await MergeAsync(files));

        Assert.Equal(expected, string.Join(", ", ((BettererIssues)BettererResultsFile.Read(PathOf("ours"))["t"]).All));
        Assert.Equal(theirs, File.ReadAllText(PathOf("theirs")));
    }

    [Theory]
    [InlineData( // version 2 has the rule in the message
        """{ "version": 2, "results": { "t": { "a.cs": [ { "line": 3, "column": 5, "message": "CS8602: Bad." } ] } } }""",
        """{ "version": "3", "results": { "t": { "a.cs": [ { "line": 3, "column": 5, "rule": "CS8602", "message": "Bad." } ] } } }""")]
    [InlineData(
        """{ "version": 2, "results": { "t": { "a.cs": [ { "line": 3, "column": 5, "message": "WHITESPACE: Bad." } ] } } }""",
        """{ "version": "3", "results": { "t": { "a.cs": [ { "line": 3, "column": 5, "rule": "WHITESPACE", "message": "Bad." } ] } } }""")]
    [InlineData( // and so has version 3 if no issue has a file
        """{ "version": "3", "results": { "t": [ "CS5001: Bad." ] } }""",
        """{ "version": "3", "results": { "t": { "": [ { "rule": "CS5001", "message": "Bad." } ] } } }""")]
    public async Task SameIssue_NewOnBothSides_CountsOnce_HoweverItIsWritten(string ours, string theirs)
    {
        Write("base");
        Write("ours", ours);
        Write("theirs", theirs);

        Assert.Equal(0, await MergeAsync("base", "ours", "theirs"));
        Assert.Single(((BettererIssues)BettererResultsFile.Read(PathOf("ours"))["t"]).All);
    }

    private Task<int> MergeAsync(params string[] files) => new BettererCommands([], TextWriter.Null, TextWriter.Null, Root).RunAsync(["merge", .. files]);
}
