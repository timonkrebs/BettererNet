using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererResultsMergeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static JsonArray Arr(params string[] values) => new(values.Select(v => (JsonNode?)v).ToArray());

    [Fact]
    public void Numbers_TakeMinimum()
    {
        var ours = BettererResultsFile.Create("ours");
        ours.Set("count", JsonValue.Create(3L));
        var theirs = BettererResultsFile.Create("theirs");
        theirs.Set("count", JsonValue.Create(5L));

        var merged = BettererResultsMerge.Merge(ours, theirs);

        Assert.Equal(3, merged["count"].GetValue<long>());
    }

    [Theory]
    [InlineData(70, 80, 90, 90)] // both went up: 90 is better if bigger is better, and accepted as worse otherwise
    [InlineData(10, 9.5, 2.5, 2.5)] // both went down
    [InlineData(80, 80, 90, 90)] // only one side changed
    [InlineData(80, 90, 80, 90)]
    [InlineData(5, 3, 8, 5)] // opposite directions: the file does not say which one is better
    public void Numbers_WithBase_TakeTheOneFurtherFromIt(double origin, double ours, double theirs, double expected)
    {
        Assert.Equal(expected, Merge(JsonValue.Create(origin), JsonValue.Create(ours), JsonValue.Create(theirs))!.GetValue<double>());
    }

    [Fact]
    public void Decimals_WithoutBase_TakeMinimum()
    {
        Assert.Equal(2.5, Merge(null, JsonValue.Create(9.5), JsonValue.Create(2.5))!.GetValue<double>());
    }

    [Fact]
    public void Issues_FixedOnEitherSide_AreDropped_AndMovedOnesAreKept()
    {
        var origin = Issues(("a.txt", 1, "TODO"), ("a.txt", 5, "TODO"), ("a.txt", 9, "TODO"), ("a.txt", 12, "FIXME"), ("b.txt", 1, "TODO"));
        var ours = Issues(("a.txt", 4, "TODO"), ("a.txt", 8, "TODO"), ("a.txt", 11, "FIXME"), ("b.txt", 1, "TODO")); // fixed the first
        var theirs = Issues(("a.txt", 1, "TODO"), ("a.txt", 5, "TODO"), ("a.txt", 11, "FIXME")); // fixed the last, and b.txt

        var merged = BettererFileIssuesSerializer.Instance.Deserialize(Merge(origin, ours, theirs));

        Assert.Equal(new[] { "a.txt" }, merged.Files.Keys);
        Assert.Equal(new[] { "FIXME", "TODO" }, merged.Files["a.txt"].Select(issue => issue.Message).Order());
    }

    [Fact]
    public void Issues_FixedOnBothSides_CountOnce()
    {
        var origin = Issues(("a.txt", 1, "TODO"), ("a.txt", 5, "TODO"), ("a.txt", 9, "FIXME"), ("a.txt", 12, "HACK"));
        var ours = Issues(("a.txt", 4, "TODO"), ("a.txt", 10, "HACK")); // both removed the first line
        var theirs = Issues(("a.txt", 4, "TODO"), ("a.txt", 8, "FIXME"));

        var merged = BettererFileIssuesSerializer.Instance.Deserialize(Merge(origin, ours, theirs));

        Assert.Equal("TODO", Assert.Single(merged.Files["a.txt"]).Message);
    }

    [Theory]
    [InlineData(5, 5)] // the same change on both sides, which git merges without a conflict
    [InlineData(5, 9)]
    [InlineData(5, 1)]
    public void Issues_Reindented_AreKeptOnce_AndTheirFixesApply(int oursColumn, int theirsColumn)
    {
        var origin = new BettererFileIssues().Add("a.txt", 1, 1, 4, "TODO").Add("a.txt", 2, 1, 5, "FIXME").Add("a.txt", 3, 1, 4, "HACK");
        var ours = new BettererFileIssues().Add("a.txt", 1, oursColumn, 4, "TODO").Add("a.txt", 2, oursColumn, 4, "HACK");
        var theirs = new BettererFileIssues().Add("a.txt", 1, theirsColumn, 4, "TODO").Add("a.txt", 2, theirsColumn, 5, "FIXME");

        var merged = BettererFileIssuesSerializer.Instance.Deserialize(Merge(Json(origin), Json(ours), Json(theirs)));

        Assert.Equal("TODO", Assert.Single(merged.Files["a.txt"]).Message);

        static JsonNode Json(BettererFileIssues issues) => BettererFileIssuesSerializer.Instance.Serialize(issues)!;
    }

    [Fact]
    public void Issues_AddedByTheSameChangeOnBothSides_AreKeptOnce()
    {
        var origin = Issues(("a.txt", 1, "TODO"), ("a.txt", 9, "HACK"));
        var ours = Issues(("a.txt", 1, "TODO"), ("a.txt", 5, "TODO"), ("a.txt", 10, "HACK"));
        var theirs = Issues(("a.txt", 1, "TODO"), ("a.txt", 5, "TODO"));

        var merged = BettererFileIssuesSerializer.Instance.Deserialize(Merge(origin, ours, theirs));

        Assert.Equal(new[] { "TODO", "TODO" }, merged.Files["a.txt"].Select(issue => issue.Message));
    }

    [Fact]
    public void Issues_AddedOnEitherSide_AreKept()
    {
        var origin = Issues(("a.txt", 1, "TODO"));
        var ours = Issues(("a.txt", 1, "TODO"), ("a.txt", 5, "TODO"), ("new.txt", 1, "TODO"));
        var theirs = Issues(("a.txt", 1, "TODO"), ("a.txt", 90, "TODO"), ("new.txt", 7, "FIXME"));

        var merged = BettererFileIssuesSerializer.Instance.Deserialize(Merge(origin, ours, theirs));

        Assert.Equal(3, merged.Files["a.txt"].Count);
        Assert.Equal(2, merged.Files["new.txt"].Count);
    }

    [Fact]
    public void TestAddedOnBothSides_KeepsTheResultsOfBoth()
    {
        var ours = BettererResultsFile.Create("ours");
        ours.Set("files", Issues(("a.txt", 1, "TODO")));
        ours.Set("names", Arr("a", "b"));
        ours.Set("count", JsonValue.Create(5));
        var theirs = BettererResultsFile.Create("theirs");
        theirs.Set("files", Issues(("b.txt", 1, "TODO")));
        theirs.Set("names", Arr("b", "c"));
        theirs.Set("count", JsonValue.Create(3));

        var merged = BettererResultsMerge.Merge(ours, theirs, BettererResultsFile.Create("base"));

        Assert.Equal(new[] { "a.txt", "b.txt" }, merged["files"].AsObject().Select(file => file.Key));
        Assert.Equal(new[] { "a", "b", "c" }, merged["names"].Deserialize<List<string>>());
        Assert.Equal(3, merged["count"].GetValue<int>());
    }

    [Fact]
    public void LastIssueFixed_DropsTheFile_SoTheMergeMatchesACleanRun()
    {
        var origin = Issues(("a.txt", 1, "TODO"), ("a.txt", 5, "FIXME"));

        var merged = Merge(origin, Issues(("a.txt", 5, "FIXME")), Issues(("a.txt", 1, "TODO")));

        Assert.Equal("{}", merged!.ToJsonString());
    }

    [Fact]
    public void PlainItems_ChangedOnBothSides_AreMergedAsASet()
    {
        var merged = Merge(Arr("a", "b", "c"), Arr("b", "c", "x"), Arr("a", "c", "x", "y"));

        Assert.Equal(new[] { "c", "x", "y" }, merged!.Deserialize<List<string>>());
    }

    [Fact]
    public void CustomObjects_KeepEmptyListsAndNulls()
    {
        var origin = new JsonObject { ["names"] = Arr("a", "b"), ["note"] = null, ["gone"] = 1, ["count"] = 5 };
        var ours = new JsonObject { ["names"] = Arr("a"), ["note"] = null, ["gone"] = 1, ["count"] = 4 };
        var theirs = new JsonObject { ["names"] = Arr("b"), ["note"] = null, ["count"] = 3, ["added"] = 7 };

        var merged = Merge(origin, ours, theirs)!.AsObject();

        Assert.Equal("""{"added":7,"count":3,"names":[],"note":null}""", merged.ToJsonString());
    }

    private static JsonNode? Merge(JsonNode? origin, JsonNode ours, JsonNode theirs)
    {
        static BettererResultsFile File(JsonNode? value)
        {
            var file = BettererResultsFile.Create("results");
            if (value is not null)
            {
                file.Set("t", value);
            }

            return file;
        }

        return BettererResultsMerge.Merge(File(ours), File(theirs), File(origin)).GetValueOrDefault("t");
    }

    private static JsonNode Issues(params (string File, int Line, string Message)[] issues)
    {
        var result = new BettererFileIssues();
        foreach (var (file, line, message) in issues)
        {
            result.Add(file, line, 1, message.Length, message);
        }

        return BettererFileIssuesSerializer.Instance.Serialize(result)!;
    }

    [Fact]
    public void Arrays_TakeIntersection()
    {
        var ours = BettererResultsFile.Create("ours");
        ours.Set("a", Arr("x", "y"));
        var theirs = BettererResultsFile.Create("theirs");
        theirs.Set("a", Arr("y", "z"));

        var merged = BettererResultsMerge.Merge(ours, theirs);

        Assert.Equal(new[] { "y" }, merged["a"].Deserialize<List<string>>());
    }

    [Fact]
    public void Objects_IntersectFilesAndIssues()
    {
        var ours = BettererResultsFile.Create("ours");
        ours.Set("t", new JsonObject { ["A.cs"] = Arr("i1", "i2"), ["B.cs"] = Arr("i3") });
        var theirs = BettererResultsFile.Create("theirs");
        theirs.Set("t", new JsonObject { ["A.cs"] = Arr("i2", "i4") });

        var merged = BettererResultsMerge.Merge(ours, theirs).ToDictionary(p => p.Key, p => p.Value);
        var value = merged["t"].AsObject();

        Assert.False(value.ContainsKey("B.cs")); // fixed on theirs -> dropped
        Assert.Equal(new[] { "i2" }, value["A.cs"]!.Deserialize<List<string>>());
    }

    [Fact]
    public void TestPresentInOnlyOneSide_IsKept()
    {
        var ours = BettererResultsFile.Create("ours");
        ours.Set("only", JsonValue.Create(2L));
        var theirs = BettererResultsFile.Create("theirs");

        var merged = BettererResultsMerge.Merge(ours, theirs);

        Assert.True(merged.ContainsKey("only"));
    }

    [Fact]
    public async Task MergeFilesAsync_WritesTightestBaseline()
    {
        var oursPath = Path.Combine(_dir, "ours.results");
        var theirsPath = Path.Combine(_dir, "theirs.results");

        var ours = BettererResultsFile.Create(oursPath);
        ours.Set("count", JsonValue.Create(3L));
        await ours.SaveAsync();
        var theirs = BettererResultsFile.Create(theirsPath);
        theirs.Set("count", JsonValue.Create(5L));
        await theirs.SaveAsync();

        await BettererResultsMerge.MergeFilesAsync(oursPath, theirsPath, oursPath);

        var merged = await BettererResultsFile.LoadAsync(oursPath);
        Assert.Equal(3, merged.Results["count"].GetValue<long>());
    }
}
