using Xunit;

namespace BettererNet.Tests;

public sealed class BettererFileTestTests
{
    [Fact]
    public void Add_AccumulatesIssuesAndCount()
    {
        var issues = new BettererFileIssues()
            .Add("A.cs", 1, 1, 3, "msg1")
            .Add("A.cs", 5, 2, 4, "msg2")
            .Add("B.cs", 1, 1, 1, "msg3");

        Assert.Equal(3, issues.TotalCount);
        Assert.Equal(2, issues.Files["A.cs"].Count);
    }

    [Fact]
    public void IssueHash_IsLineIndependent_ButContentSensitive()
    {
        var onLine1 = new BettererFileIssues().Add("A.cs", 1, 5, 3, "same").Files["A.cs"][0].Hash;
        var onLine99 = new BettererFileIssues().Add("A.cs", 99, 5, 3, "same").Files["A.cs"][0].Hash;
        var different = new BettererFileIssues().Add("A.cs", 1, 5, 3, "different").Files["A.cs"][0].Hash;

        Assert.Equal(onLine1, onLine99);
        Assert.NotEqual(onLine1, different);
    }

    [Fact]
    public void Serializer_RoundTrips()
    {
        var issues = new BettererFileIssues().Add("A.cs", 10, 5, 3, "bad").Add("A.cs", 1, 1, 1, "early");

        var node = BettererFileIssuesSerializer.Instance.Serialize(issues);
        var roundTripped = BettererFileIssuesSerializer.Instance.Deserialize(node);

        Assert.Equal(2, roundTripped.TotalCount);
        Assert.Equal(
            issues.Files["A.cs"].Select(issue => issue.Hash).OrderBy(hash => hash),
            roundTripped.Files["A.cs"].Select(issue => issue.Hash).OrderBy(hash => hash));
    }

    [Fact]
    public void Diff_ReportsNewAndFixed()
    {
        var baseline = new BettererFileIssues().Add("A.cs", 1, 1, 1, "keep").Add("A.cs", 2, 1, 1, "gone");
        var current = new BettererFileIssues().Add("A.cs", 1, 1, 1, "keep").Add("A.cs", 9, 1, 1, "added");

        var diff = BettererFileIssues.Diff(baseline, current);

        Assert.Equal("added", Assert.Single(diff.New).Message);
        Assert.Equal("gone", Assert.Single(diff.Fixed).Message);
    }

    [Fact]
    public void Diff_IgnoresLineMoves()
    {
        var baseline = new BettererFileIssues().Add("A.cs", 1, 1, 1, "x");
        var current = new BettererFileIssues().Add("A.cs", 50, 1, 1, "x");

        Assert.True(BettererFileIssues.Diff(baseline, current).IsUnchanged);
    }

    [Fact]
    public void Diff_IgnoresColumnMoves_ButReportsTheIssueThatReallyIsNew()
    {
        var baseline = new BettererFileIssues().Add("A.cs", 1, 1, 1, "x");
        var reindented = new BettererFileIssues().Add("A.cs", 1, 5, 1, "x");
        var added = new BettererFileIssues().Add("A.cs", 1, 9, 1, "x").Add("A.cs", 7, 1, 1, "x");

        Assert.True(BettererFileIssues.Diff(baseline, reindented).IsUnchanged);
        Assert.Equal(9, Assert.Single(BettererFileIssues.Diff(baseline, added).New).Column); // line 7 is the old one
    }

    [Theory]
    [InlineData(new[] { 10, 20 }, new[] { 3, 11, 21 }, 3)] // inserted above both
    [InlineData(new[] { 10, 20 }, new[] { 10, 15, 21 }, 15)]
    [InlineData(new[] { 10, 20 }, new[] { 10, 20, 21 }, 21)]
    [InlineData(new[] { 10 }, new[] { 9, 11 }, 9)] // equally close: the old one moved down
    public void Diff_OfEqualIssues_ReportsTheNewOne_AndTheFixedOne(int[] few, int[] many, int expectedLine)
    {
        static BettererFileIssues Issues(int[] lines) => lines.Aggregate(new BettererFileIssues(), (issues, line) => issues.Add("A.cs", line, 1, 1, "x"));

        Assert.Equal(expectedLine, Assert.Single(BettererFileIssues.Diff(Issues(few), Issues(many)).New).Line);
        Assert.Equal(expectedLine, Assert.Single(BettererFileIssues.Diff(Issues(many), Issues(few)).Fixed).Line);
    }

    [Theory]
    [InlineData("A.cs", 1)] // one fixed, one new: the total is the same
    [InlineData("B.cs", 1)]
    [InlineData("B.cs", 2)] // two fixed, one new: the total is even smaller
    public async Task FileTest_NewIssue_IsWorse_HoweverManyWereFixed(string file, int fixedIssues)
    {
        var baseline = new BettererFileIssues().Add("A.cs", 1, 1, 1, "keep");
        for (var i = 0; i < fixedIssues; i++)
        {
            baseline.Add("A.cs", 2 + i, 1, 1, $"old {i}");
        }

        var test = BettererFileTest.Create("t", () => new BettererFileIssues().Add("A.cs", 1, 1, 1, "keep").Add(file, 9, 1, 1, "new"));

        var summary = await test.RunAsync(BettererFileIssuesSerializer.Instance.Serialize(baseline), new BettererRunContext());

        Assert.Equal(BettererRunStatus.Worse, summary.Status);
    }

    [Fact]
    public async Task FileTest_MovedIssue_IsSame_AndDoesNotRequestUpdate_WithOrWithoutAGoal()
    {
        var baseline = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("A.cs", 1, 1, 1, "a"));
        BettererTest<BettererFileIssues> Test(Func<BettererFileIssues, bool>? goal) =>
            BettererFileTest.Create("t", () => new BettererFileIssues().Add("A.cs", 30, 5, 1, "a"), goal);

        var summary = await Test(null).RunAsync(baseline, new BettererRunContext());
        var complete = await Test(issues => issues.TotalCount <= 1).RunAsync(baseline, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Same, summary.Status);
        Assert.Equal(BettererRunStatus.Complete, complete.Status);
        Assert.False(summary.ShouldUpdateResults || complete.ShouldUpdateResults);
    }

    [Fact]
    public async Task FileTest_FewerIssues_IsBetter()
    {
        var baseline = BettererFileIssuesSerializer.Instance.Serialize(
            new BettererFileIssues().Add("A.cs", 1, 1, 1, "a").Add("A.cs", 2, 1, 1, "b"));
        var test = BettererFileTest.Create("t", () => new BettererFileIssues().Add("A.cs", 1, 1, 1, "a"));

        var summary = await test.RunAsync(baseline, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Better, summary.Status);
    }

    [Fact]
    public async Task FileTest_MoreIssues_IsWorse()
    {
        var baseline = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("A.cs", 1, 1, 1, "a"));
        var test = BettererFileTest.Create("t", () => new BettererFileIssues().Add("A.cs", 1, 1, 1, "a").Add("A.cs", 2, 1, 1, "b"));

        var summary = await test.RunAsync(baseline, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Worse, summary.Status);
        Assert.True(summary.IsFailure);
    }

    [Fact]
    public async Task FileTest_SameCount_IsSame_AndDoesNotRequestUpdate()
    {
        var baseline = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("A.cs", 1, 1, 1, "a"));
        var test = BettererFileTest.Create("t", () => new BettererFileIssues().Add("A.cs", 1, 1, 1, "a"));

        var summary = await test.RunAsync(baseline, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Same, summary.Status);
        Assert.False(summary.ShouldUpdateResults);
    }

    [Fact]
    public async Task FileTest_ZeroIssues_WithGoal_IsComplete()
    {
        var baseline = BettererFileIssuesSerializer.Instance.Serialize(new BettererFileIssues().Add("A.cs", 1, 1, 1, "a"));
        var test = BettererFileTest.Create("t", () => new BettererFileIssues(), goal: BettererFileTest.NoIssues);

        var summary = await test.RunAsync(baseline, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Complete, summary.Status);
        Assert.False(summary.IsFailure);
    }

    [Fact]
    public void AbsolutePath_BecomesRelative_ByDefaultToTheCurrentDirectory()
    {
        var issues = new BettererFileIssues().Add(Path.GetFullPath("App/Order.cs"), 1, 1, 0, "x");
        var elsewhere = new BettererFileIssues { BaseDirectory = Path.GetFullPath("App") }.Add(Path.GetFullPath("Lib/Price.cs"), 1, 1, 0, "x");

        Assert.Equal(["App/Order.cs"], issues.Files.Keys);
        Assert.Equal(["../Lib/Price.cs"], elsewhere.Files.Keys);
    }
}
