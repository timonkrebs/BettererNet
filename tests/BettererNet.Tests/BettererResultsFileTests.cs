using System.Globalization;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererResultsFileTests : TestInDirectory
{
    private static readonly string EveryShape = """
        {
          "version": "3",
          "results": {
            "App.Tests+\"Names\"": [
              "App.IRepository`1",
              "App.Outer+Inner",
              "App.order",
              "App.Überweisung"
            ],
            "Coverage": 71.5,
            "Nothing": [],
            "Warnings": {
              "": [
                { "rule": "CS5001", "message": "Program does not contain a static 'Main' method" },
                { "message": "No license" }
              ],
              "src/Order.cs": [
                { "message": "No header" },
                { "line": 7, "message": "Uncovered line" },
                { "line": 14, "column": 5, "message": "TODO2: later" },
                { "line": 14, "column": 20, "rule": "CS8603", "message": "Possible null reference return." }
              ],
              "src/größe \"L\".cs": [
                { "line": 3, "column": 5, "message": "\"Straße\" <prüfen>\t& C:\\temp\u0000" }
              ]
            },
            "custom": {"total":5}
          }
        }

        """.ReplaceLineEndings("\n");

    // The same without the custom one, which no test can create, and in another order.
    private static Dictionary<string, BettererResult> Results => new()
    {
        ["Warnings"] = new BettererIssues(
        [
            new("\"Straße\" <prüfen>\t& C:\\temp\0") { File = "src/größe \"L\".cs", Line = 3, Column = 5 },
            new("Possible null reference return.") { File = "src/Order.cs", Line = 14, Column = 20, Rule = "CS8603" },
            new("TODO2: later") { File = "src/Order.cs", Line = 14, Column = 5 },
            new("Uncovered line") { File = "src/Order.cs", Line = 7 },
            new("No header") { File = "src/Order.cs" },
            new("Program does not contain a static 'Main' method") { Rule = "CS5001" },
            new("No license"),
        ]),
        ["Nothing"] = new BettererIssues([]),
        ["Coverage"] = new BettererNumber(71.5),
        ["App.Tests+\"Names\""] = new BettererIssues([new("App.Überweisung"), new("App.order"), new("App.Outer+Inner"), new("App.IRepository`1")]),
    };

    [Fact]
    public async Task Write_GivesTheSameText_InAnyOrder_AndOnEverySystem()
    {
        CultureInfo.CurrentCulture = new CultureInfo(string.Empty) { NumberFormat = { NumberDecimalSeparator = "," } }; // as in German
        Write(".betterer.results", """{ "version": "3", "results": { "custom": { "total": 5 } } }""");
        var results = BettererResultsFile.Read(ResultsPath);
        foreach (var (name, result) in Results)
        {
            results.Add(name, result);
        }

        BettererResultsFile.Write(ResultsPath, results);

        Assert.Equal(EveryShape, await File.ReadAllTextAsync(ResultsPath));
    }

    [Fact]
    public void Read_GivesTheSameResultsBack_AndWritingThemTheSameBytes()
    {
        Write(".betterer.results", EveryShape);
        var bytes = File.ReadAllBytes(ResultsPath);

        var results = BettererResultsFile.Read(ResultsPath);
        BettererResultsFile.Write(ResultsPath, results);

        Assert.Equivalent(Results, results);
        Assert.Equal(bytes, File.ReadAllBytes(ResultsPath));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(-0.5, "-0.5")]
    [InlineData(0.1 + 0.2, "0.30000000000000004")]
    [InlineData(1e21, "1E+21")]
    public void Number_IsReadBackExactly(double number, string expected)
    {
        WriteResult(new BettererNumber(number));

        Assert.Contains($"\"t\": {expected}\n", File.ReadAllText(ResultsPath));
        Assert.Equal(number, ((BettererNumber)Recorded("t")!).Value);
    }

    [Theory]
    [InlineData(double.NaN, "NaN")]
    [InlineData(double.NegativeInfinity, "-Infinity")]
    public void Number_ThatNoFileCanHold_IsRefused(double number, string expected) =>
        Assert.StartsWith(expected, Assert.Throws<ArgumentException>(() => new BettererNumber(number)).Message);

    [Fact]
    public void Version2_IsReadAlike()
    {
        // From results files of this repository.
        Write(".betterer.results", """
            {
              "version": 2,
              "results": {
                "No async void": {},
                "No sync-over-async": {
                  "src/BettererNet.Cli/BettererHistoryReporter.cs": [
                    {
                      "column": 28,
                      "hash": "dc39251cbed053d5",
                      "length": 25,
                      "line": 28,
                      "message": ".GetAwaiter().GetResult()"
                    },
                    {
                      "column": 62,
                      "hash": "f96da5e5f5bf945a",
                      "length": 25,
                      "line": 26,
                      "message": ".GetAwaiter().GetResult()"
                    }
                  ]
                },
                "No warnings": {
                  "samples/SampleProject/BadStuff.cs": [
                    {
                      "column": 20,
                      "hash": "9307e93680ba9c52",
                      "length": 4,
                      "line": 14,
                      "message": "CS8603: Possible null reference return."
                    }
                  ]
                },
                "SampleTests.DoNotHaveInterfacePrefix_MatchesFound": [
                  "SampleProject.BadInterface",
                  "SampleProject.BadInterfaceC"
                ]
              }
            }
            """);

        BettererResultsFile.Write(ResultsPath, BettererResultsFile.Read(ResultsPath));

        Assert.Equal(
            """
            {
              "version": "3",
              "results": {
                "No async void": [],
                "No sync-over-async": {
                  "src/BettererNet.Cli/BettererHistoryReporter.cs": [
                    { "line": 26, "column": 62, "message": ".GetAwaiter().GetResult()" },
                    { "line": 28, "column": 28, "message": ".GetAwaiter().GetResult()" }
                  ]
                },
                "No warnings": {
                  "samples/SampleProject/BadStuff.cs": [
                    { "line": 14, "column": 20, "rule": "CS8603", "message": "Possible null reference return." }
                  ]
                },
                "SampleTests.DoNotHaveInterfacePrefix_MatchesFound": [
                  "SampleProject.BadInterface",
                  "SampleProject.BadInterfaceC"
                ]
              }
            }

            """.ReplaceLineEndings("\n"),
            File.ReadAllText(ResultsPath));
    }

    [Theory]
    [InlineData("CS8602", "Dereference of a possibly null reference.")]
    [InlineData("WHITESPACE", "Fix whitespace formatting.")]
    [InlineData("no-unused-vars", "'x' is never used.")]
    public async Task Version2_HasTheRuleInTheMessage_AndTheIssueIsStillKnown(string rule, string message)
    {
        Write(".betterer.results", $$"""
            { "version": 2, "results": { "t": { "a.cs": [ { "column": 5, "hash": "0", "length": 4, "line": 3, "message": "{{rule}}: {{message}}" } ] } } }
            """);

        var run = await RunAsync(new BettererTest("t", _ => [new(message) { File = "a.cs", Line = 4, Column = 5, Rule = rule }]));

        Assert.Equal(BettererRunStatus.Same, run.Status);
    }

    // Tests with a serializer of their own could store anything in version 2.
    [Theory]
    [InlineData("""{"total":5}""")]
    [InlineData("""["a",1]""")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    [InlineData("""{"a.cs":[{"line":1}]}""")]
    [InlineData("""{"a.cs":[{"message":"x","line":"12"}]}""")]
    [InlineData("""{"a.cs":[{"message":["x","y"]}]}""")]
    [InlineData("""{"Größe":"it's 5 < 6"}""")]
    public async Task ResultOfAnotherShape_OnlyFailsItsOwnTest_AndStaysAsItIs(string json)
    {
        Write(".betterer.results", $$"""{ "version": 2, "results": { "custom": {{json}}, "number": 2 } }""");

        Assert.Equal(BettererRunStatus.Failed, (await RunAsync(new BettererTest("custom", () => 1))).Status);
        Assert.Equal(BettererRunStatus.Better, (await RunAsync(new BettererTest("number", () => 1))).Status);
        Assert.Contains($"\"custom\": {json},", File.ReadAllText(ResultsPath));
    }

    [Fact]
    public async Task HalfAnEmoji_IsRecorded_AndRecognized()
    {
        // An emoji has two characters in .NET, and this pattern finds each of them on its own.
        Write("a.txt", "😀");
        var test = BettererRegexTest.Create("t", @"[^\x00-\x7F]", ["*.txt"]);

        Assert.Equal(BettererRunStatus.New, (await RunAsync(test)).Status);
        Assert.Equal(BettererRunStatus.Same, (await RunAsync(test)).Status);
    }

    [Fact]
    public async Task SameIssues_InAnotherOrder_AreNoReasonToWrite()
    {
        await RunAsync(new BettererTest("t", () => ["b", "a"]));
        File.AppendAllText(ResultsPath, "\n"); // gone as soon as the file is written again

        Assert.Equal(BettererRunStatus.Same, (await RunAsync(new BettererTest("t", () => ["a", "b"]))).Status);
        Assert.EndsWith("\n\n", File.ReadAllText(ResultsPath));
    }

    // Such as an error of the compiler about the whole project.
    [Fact]
    public void IssuesWithoutAFile_KeepWhatElseIsKnown()
    {
        var issues = new BettererIssues([new("No entry point") { Rule = "CS5001" }, new("b") { Line = 1 }, new("a") { Line = 2, Column = 3 }, new("c")]);

        WriteResult(issues);

        Assert.Equal(issues.All, ((BettererIssues)Recorded("t")!).All);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\n")]
    public void Read_WithoutAFile_OrFromAnEmptyOne_GivesNoResults(string? content)
    {
        if (content is not null)
        {
            Write(".betterer.results", content);
        }

        Assert.Empty(BettererResultsFile.Read(ResultsPath));
    }

    [Theory]
    [InlineData("<<<<<<< HEAD\n{}\n=======\n{}\n>>>>>>> feature\n", "contains conflict markers. Merge both versions of the file with `betterernet merge <base> <ours> <theirs>`. ")]
    [InlineData("{ \"results\": ", "is not a valid results file: ")]
    [InlineData("[]", "is not a valid results file: Expected a JSON object.")]
    [InlineData("""{ "version": "two" }""", "is not a valid results file: Its version is two, but this version of BettererNet reads 2 and 3.")]
    [InlineData("""{ "results": {} }""", "is not a valid results file: Its version is missing, but")]
    [InlineData("""{ "version": 9, "results": {} }""", "is not a valid results file: Its version is 9, but")]
    [InlineData("""{ "version": "3", "results": { "t": 1, "t": 2 } }""", "is not a valid results file: ")] // git merged it line by line
    public void Read_OfADamagedFile_NamesTheFileAndTheProblem(string content, string expected)
    {
        Write(".betterer.results", content);

        var error = Assert.Throws<InvalidDataException>(() => BettererResultsFile.Read(ResultsPath));

        Assert.StartsWith($"'{ResultsPath}' {expected}", error.Message);
    }

    [Fact]
    public void Write_CreatesTheFolder_AndLeavesNoTemporaryFile()
    {
        var path = PathOf("new/folder/.betterer.results");

        BettererResultsFile.Write(path, Results);

        Assert.Equal([path], Directory.GetFiles(PathOf("new/folder")));
    }

    [Fact]
    public void Write_WithoutResults_KeepsTheFile()
    {
        BettererResultsFile.Write(ResultsPath, Results);
        BettererResultsFile.Write(ResultsPath, new Dictionary<string, BettererResult>());

        Assert.Equal("{\n  \"version\": \"3\",\n  \"results\": {}\n}\n", File.ReadAllText(ResultsPath));
    }

    [Theory]
    [InlineData(null, 0, 0, null, "TODO")]
    [InlineData(null, 0, 0, "CS1030", "CS1030: TODO")]
    [InlineData("a.cs", 0, 0, null, "a.cs TODO")]
    [InlineData("a.cs", 3, 0, null, "a.cs:3 TODO")]
    [InlineData("a.cs", 3, 5, "CS1030", "a.cs:3:5 CS1030: TODO")]
    public void Issue_FitsOnOneLine(string? file, int line, int column, string? rule, string expected) =>
        Assert.Equal(expected, new BettererIssue("TODO") { File = file, Line = line, Column = column, Rule = rule }.ToString());

    [Fact]
    public void Issue_WithALevelThatDoesNotExist_IsRefused() =>
        Assert.Equal(
            "'fatal' is not a level. Expected: none, note, warning, error.",
            Assert.Throws<ArgumentException>(() => new BettererIssue("TODO") { Level = "fatal" }).Message);

    private void WriteResult(BettererResult result) =>
        BettererResultsFile.Write(ResultsPath, new Dictionary<string, BettererResult> { ["t"] = result });
}
