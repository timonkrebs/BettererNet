using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRenamesTests : TestInDirectory
{
    private static readonly BettererTest Todos = BettererRegexTest.Create("t", "TODO", ["**/*.cs"]);

    // What the renamed file contains, instead of two TODOs. The test that fails for that, its reason, and the new issues.
    public static TheoryData<string, BettererTest, string, string> Failures => new()
    {
        { "TODO\nTODO\n\n\nTODO", Todos, "got worse: 1 new issue(s)", "Price.cs:5:1 TODO" },
        { "TODO\nTODO", Todos with { Budget = 1 }, "is over budget: 2 issue(s) instead of at most 1", "" },
        { "TODO\nTODO", Todos with { Goal = 1, Deadline = new(2001, 2, 3) }, "did not meet its goal of 1 by 2001-02-03: 2 issue(s)", "" },
        { "TODO\nTODO\n\n\nTODO", Todos with { Tolerance = 1 }, "finds issues, but BiggerIsBetter and Tolerance are for numbers", "" },
    };

    private IEnumerable<string> RecordedIssues => ((BettererIssues)Recorded("t")!).All.Select(issue => issue.ToString());

    // The files with issues before and now, each with the lines of its issues, and which file has which name now.
    [Theory]
    [InlineData("src/a.cs:1,5,9", "lib/a.cs:1,5,9", "src/a.cs > lib/a.cs")]
    [InlineData("src/a.cs:1,5,9", "lib/A.cs:7", "src/a.cs > lib/A.cs")] // moved and mostly fixed
    [InlineData("src/a.cs:1", "Src/A.cs:1", "")] // still the same file
    [InlineData("a.cs:1,5,9", "b.cs:3,7,11", "a.cs > b.cs")]
    [InlineData("a.cs:1,5,9,12", "b.cs:1,5", "a.cs > b.cs")] // half of them are fixed
    [InlineData("a.cs:1,5", "b.cs:1,5,9,12", "a.cs > b.cs")] // as many are new
    [InlineData("a.cs:1,5,9,12,15", "b.cs:1,5", "")] // new code that has two issues of the kind that the old code was full of
    [InlineData("a.cs:1,5", "b.cs:1,5,9,12,15", "")]
    [InlineData("a.cs:1,5", "", "")]
    [InlineData("", "a.cs:1,5", "")]
    [InlineData("a.cs:1 b.cs:1", "b.cs:1,5", "")] // b.cs had issues before, so it is no new name
    [InlineData("a.cs:1,2 b.cs:7,8,9", "c.cs:1,2 d.cs:7,8,9", "a.cs > c.cs, b.cs > d.cs")] // by their number
    [InlineData("a.cs:1,2 b.cs:7,8", "c.cs:7,8 d.cs:1,2", "a.cs > d.cs, b.cs > c.cs")] // by their lines
    [InlineData("a.cs:1,2 b.cs:7,8", "c.cs:1,2", "a.cs > c.cs")] // a file only gets one new name, and every name one file
    [InlineData("a.cs:1,2", "b.cs:3,4 c.cs:1,2", "a.cs > c.cs")]
    [InlineData("x/a.cs:1,2 y/a.cs:7,8", "z/x/a.cs:1,2 z/y/a.cs:7,8", "x/a.cs > z/x/a.cs, y/a.cs > z/y/a.cs")]
    [InlineData("x/a.cs:1,2 y/a.cs:7,8", "z/x/a.cs:7,8 z/y/a.cs:1,2", "x/a.cs > z/x/a.cs, y/a.cs > z/y/a.cs")] // by their folders
    [InlineData("x/a.cs:1,2 y/a.cs:7,8", "z/x/a.cs:7 z/y/a.cs:1", "x/a.cs > z/x/a.cs, y/a.cs > z/y/a.cs")]
    [InlineData("x/a.cs:1,2,3", "y/a.cs:7,8 z/b.cs:1,2", "x/a.cs > y/a.cs")] // The name counts more than the lines,
    [InlineData("x/a.cs:1,2 x/b.cs:3", "y/a.cs:3 y/c.cs:1,2", "x/a.cs > y/c.cs, x/b.cs > y/a.cs")] // but less than the issues.
    public void File_IsRecognizedByItsIssues(string before, string now, string expected)
    {
        Assert.Equal(expected, Describe(BettererRenames.Find(Issues(before), Issues(now))));

        // The new files exist, and the old ones do not.
        Assert.Equal(expected, Describe(BettererRenames.Find(Issues(before), Issues(now), file => Issues(now).All.Any(issue => issue.File == file))));
    }

    // Also if another file gets an old name in the same change.
    [Fact]
    public void OnlyRenaming_MakesNoIssueNew()
    {
        var random = new Random(1);
        for (var round = 0; round < 1000; round++)
        {
            string[] names = [.. from folder in "xyz" from file in "abc" select $"{folder}/{file}.cs"];
            random.Shuffle(names);
            var before = new BettererIssues(
                from name in names[..4]
                from _ in Enumerable.Range(0, random.Next(1, 5))
                select new BettererIssue(random.Next(2) == 0 ? "x" : "y") { File = name, Line = random.Next(1, 20) });
            var now = before.Rename(names[..4].Zip(names[4..8]).ToDictionary(name => name.First, name => name.Second));

            Assert.Empty(now.ChangesSince(before.Rename(BettererRenames.Find(before, now))).New);
        }
    }

    [Theory]
    [InlineData("a.cs b.cs", "")] // the old one still exists
    [InlineData("", "")] // web pages, for example, or the files of another machine: nobody knows whether they still exist
    [InlineData("b.cs", "a.cs > b.cs")]
    public void OldFile_HasToBeGone(string existing, string expected) =>
        Assert.Equal(expected, Describe(BettererRenames.Find(Issues("a.cs:1"), Issues("b.cs:1"), file => existing.Split(' ').Contains(file))));

    // Comparing 5000 files with 5000 others takes a quarter of a minute and gigabytes of memory. A common path is faster.
    [Theory]
    [InlineData("src/File{0}.cs", "lib/File{0}.cs", 3, 5000)]
    [InlineData("src/{0}/Index.cs", "lib/{0}/Index.cs", 3, 5000)]
    [InlineData("src/{0}/Index.cs", "lib/{0}/Index.cs", 2, 5000)] // One of three issues is fixed in every file.
    [InlineData("src/Old{0}.cs", "src/New{0}.cs", 3, 200)] // Each of these has been compared with 5000 others.
    public void ManyFiles_CanMove_ButOnlySomeAreRecognizedByTheirIssues(string before, string now, int issuesNow, int expected)
    {
        var renames = BettererRenames.Find(Of(before, 3), Of(now, issuesNow));

        Assert.Equal(expected, renames.Count);
        Assert.All(renames, rename => Assert.Equal(string.Concat(rename.Key.Where(char.IsDigit)), string.Concat(rename.Value.Where(char.IsDigit))));

        // The number is also the line, so that the files differ. In a folder that was moved, only the path tells them apart.
        static BettererIssues Of(string path, int issues) => new(
            from index in Enumerable.Range(0, 5000)
            from _ in Enumerable.Range(0, issues)
            select new BettererIssue("x") { File = string.Format(path, index), Line = path.Contains("Index") ? 1 : index });
    }

    [Fact]
    public void RenamedFile_IsRecognized_WhenABigFolderWasMovedAtTheSameTime()
    {
        static BettererIssues Of(string folder, string name) =>
            Issues($"{string.Join(' ', Enumerable.Range(0, 5000).Select(index => $"{folder}/{index}.cs:1"))} {folder}/{name}:1");

        Assert.Equal("lib/new.cs", BettererRenames.Find(Of("src", "old.cs"), Of("lib", "new.cs"))["src/old.cs"]);
    }

    [Fact]
    public void Issues_HaveToSayTheSame()
    {
        BettererIssues Of(string file, params string[] messages) => new(messages.Select(message => new BettererIssue(message) { File = file, Line = 1 }));

        Assert.Equal("a.cs > b.cs", Describe(BettererRenames.Find(Of("a.cs", "x", "x", "Order is null"), Of("b.cs", "x", "x", "Price is null"))));
        Assert.Empty(BettererRenames.Find(Of("a.cs", "x", "y", "z"), Of("b.cs", "x", "x", "x")));
        Assert.Empty(BettererRenames.Find(Of("x/a.cs", "x"), Of("y/a.cs", "y")));
        Assert.Empty(BettererRenames.Find(new([new("App.Order")]), new([new("App.Price")]))); // names without a file

        // Moving a file to another namespace often moves its lines, too.
        Assert.Equal("a.cs > b.cs", Describe(BettererRenames.Find(Of("a.cs", "It duplicates line 7."), Of("b.cs", "It duplicates line 8."))));
    }

    [Theory]
    [InlineData(null, "Same")]
    [InlineData(2.0, "Complete")]
    public async Task RenamedFile_Passes_AndIsRecorded_BecauseAnotherOneCanGetTheOldName(double? goal, string status)
    {
        Write("src/Order.cs", "TODO\nTODO");
        var test = Todos with { Goal = goal };
        await RunAsync(test);

        // In C#, the namespace changes with the folder, which can also move the lines.
        File.Delete(PathOf("src/Order.cs"));
        Write("src/Orders/PurchaseOrder.cs", "\nTODO\nTODO");
        var onCi = await RunAsync(test, isReadOnly: true);
        Assert.Equal((status, false), (onCi.Status.ToString(), onCi.IsOutOfDate));
        Assert.Equal(["src/Order.cs:1:1 TODO", "src/Order.cs:2:1 TODO"], RecordedIssues);

        Assert.Equal(status, (await RunAsync(test)).Status.ToString());
        Assert.Equal(["src/Orders/PurchaseOrder.cs:2:1 TODO", "src/Orders/PurchaseOrder.cs:3:1 TODO"], RecordedIssues);

        Write("src/Order.cs", "class Order;");
        Assert.Equal(status, (await RunAsync(test, isReadOnly: true)).Status.ToString());
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task RenamedFile_IsNotRecorded_IfTheRunFails(string content, BettererTest test, string reason, string newIssues)
    {
        Write("Order.cs", "TODO\nTODO");
        await RunAsync(Todos);

        File.Delete(PathOf("Order.cs"));
        Write("Price.cs", content);

        var run = await RunAsync(test);
        Assert.Equal((reason, newIssues), (run.Reason, string.Join(", ", run.NewIssues)));
        Assert.Equal(["Order.cs:1:1 TODO", "Order.cs:2:1 TODO"], RecordedIssues);
    }

    [Fact]
    public async Task IssueInAnotherFile_IsNew_IfTheOldFileStillExists()
    {
        Write("Order.cs", "TODO");
        Write("Price.cs");
        await RunAsync(Todos);

        // The issue in the first file is fixed, but the file is still there.
        File.Move(PathOf("Order.cs"), PathOf("Price.cs"), overwrite: true);
        Write("Order.cs");

        Assert.Equal("Price.cs:1:1 TODO", Assert.Single((await RunAsync(Todos)).NewIssues).ToString());
    }

    private static string Describe(IReadOnlyDictionary<string, string> renames) =>
        string.Join(", ", renames.OrderBy(rename => rename.Key, StringComparer.Ordinal).Select(rename => $"{rename.Key} > {rename.Value}"));

    private static BettererIssues Issues(string files) => new(
        from file in files.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        let parts = file.Split(':', ',')
        from line in parts[1..]
        select new BettererIssue("x") { File = parts[0], Line = int.Parse(line) });
}
