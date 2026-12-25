using System.Globalization;
using System.Text.Json.Nodes;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererConfigFileTests : TestInDirectory
{
    [Fact]
    public void AllTypes_AreRead_InTheOrderOfTheFile()
    {
        var config = Write("betterer.json", """
            {
              "$schema": "betterer.schema.json",
              "results": ".betterer.results",
              "tests": {
                "Todos": { "type": "regex", "pattern": "TODO", "includes": ["**/*.cs"] },
                "Build": { "type": "build", "project": "App.sln", "diagnostics": ["CS86*"], "configuration": "Release" },
                "Cov": { "type": "coverage", "report": "coverage.cobertura.xml" },
                "Sarif": { "type": "sarif", "report": "a.sarif", "levels": ["error"] },
                "Fmt": { "type": "format", "report": "format-report.json" }
              }
            }
            """);

        var (tests, results) = BettererConfigFile.Load(config);

        Assert.Equal(["Todos", "Build", "Cov", "Sarif", "Fmt"], tests.Select(test => test.Name));
        Assert.Equal(ResultsPath, results);
    }

    // Visual Studio likes to save files with a byte order mark.
    [Fact]
    public void ByteOrderMark_Comments_AndTrailingCommas_AreAllowed()
    {
        var config = Write("betterer.jsonc", "\uFEFF" + """
            {
              // a comment
              "tests": {
                "Todos": { "type": "regex", "pattern": "TODO", "includes": ["**/*.cs"] },
              },
            }
            """);

        Assert.Single(BettererConfigFile.Load(config).Tests);
    }

    [Fact]
    public void CompiledConfiguration_IsRefused_AndTheMessageSaysWhatToDo()
    {
        var error = Assert.Throws<InvalidDataException>(() => BettererConfigFile.Load(PathOf("Suite.DLL")));

        Assert.StartsWith("Compiled configurations are gone. Define the tests in a script instead: https://", error.Message);
    }

    [Theory]
    [InlineData("", "tool/.betterer.results")]
    [InlineData(""" "results": "all.results", """, "tool/all.results")]
    [InlineData(""" "results": "../shared/.betterer.results", """, "shared/.betterer.results")]
    public void ResultsPath_StartsInTheDirectoryOfTheConfiguration(string results, string expected)
    {
        var config = Write("tool/betterer.json", $$"""{ {{results}} "tests": {} }""");

        Assert.Equal(PathOf(expected), BettererConfigFile.Load(config).ResultsPath);
    }

    [Theory]
    [InlineData(""" "type": "regex", "pattern": "TODO" """)]
    [InlineData(""" "type": "build" """)]
    [InlineData(""" "type": "coverage", "report": "coverage.xml" """)]
    [InlineData(""" "type": "sarif", "report": "a.sarif" """)]
    [InlineData(""" "type": "format", "report": "format.json" """)]
    [InlineData(""" "type": "Sarif", "report": "a.sarif", "levels": ["Error"] """)] // the case does not matter
    public void Options_ReachEveryTypeOfTest_AndNullIsNone(string keys)
    {
        var all = LoadTest($$"""{{keys}}, "goal": 0, "deadline": "2027-06-30", "budget": 2, "owner": "team-platform", "skip": true""");
        var none = LoadTest($$"""{{keys}}, "goal": null, "deadline": null, "budget": null, "owner": null, "skip": null""");

        Assert.Equal((0, new DateOnly(2027, 6, 30), 2, "team-platform", true), (all.Goal, all.Deadline, all.Budget, all.Owner, all.IsSkipped));
        Assert.Equal((null, null, null, null, false), (none.Goal, none.Deadline, none.Budget, none.Owner, none.IsSkipped));
    }

    [Fact]
    public async Task Budget_IsApplied_AndTheRunNamesTheOwner()
    {
        Write("src/a.cs", "// TODO one\n// TODO two\n");

        var run = await RunAsync(LoadTest(""" "type": "regex", "pattern": "TODO", "budget": 1, "owner": "team-platform" """));

        Assert.True(run.IsOverBudget);
        Assert.Equal(BettererRunStatus.Worse, run.Status);
        Assert.Equal("team-platform", run.Test.Owner);
    }

    [Theory]
    [InlineData("", "a.cs:1:4 TODO", "src/b.cs:2:4 TODO")]
    [InlineData(""" "includes": null, "excludes": null, "directory": null, "ignoreCase": null, """, "a.cs:1:4 TODO", "src/b.cs:2:4 TODO")]
    [InlineData(""" "includes": ["**/*.txt"], """, "src/c.txt:1:1 TODO")]
    [InlineData(""" "excludes": ["src/**"], """, "a.cs:1:4 TODO", "obj/d.cs:1:4 TODO")]
    [InlineData(""" "directory": "src", """, "src/b.cs:2:4 TODO")]
    [InlineData(""" "ignoreCase": true, """, "a.cs:1:4 TODO", "src/b.cs:1:4 todo", "src/b.cs:2:4 TODO")]
    public async Task RegexTest_SearchesTheGivenFiles_AndLeavesOutObj(string keys, params string[] expected)
    {
        Write("a.cs", "// TODO one");
        Write("src/b.cs", "// todo two\n// TODO three");
        Write("src/c.txt", "TODO four");
        Write("obj/d.cs", "// TODO five");

        var issues = await FindAsync(LoadTest($$"""{{keys}} "type": "regex", "pattern": "TODO" """));

        Assert.Equal(expected, issues.Select(issue => issue.ToString()));
    }

    // The results are shared, so they must not depend on the language of a machine. In Turkish, I is not the capital of i.
    [Fact]
    public async Task IgnoreCase_MeansTheSameOnEveryMachine()
    {
        Write("a.cs", "// TITLE");
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR"); // only until this method ends, because it is async

        Assert.Single(await FindAsync(LoadTest(""" "type": "regex", "pattern": "title", "ignoreCase": true """)));
    }

    [Theory]
    [InlineData(""" "type": "coverage", "report": "reports/coverage.xml" """, "a.cs:3 Uncovered line")]
    [InlineData(""" "type": "sarif", "report": "reports/a.sarif", "levels": ["note"] """, "a hint")]
    [InlineData(""" "type": "format", "report": "reports/format.json", "diagnostics": ["IDE*"] """, "a.cs:1 IDE0055: Fix formatting")]
    public async Task ReportTests_ReadTheGivenReport_AndTakeWhatIsAskedFor(string keys, string expected)
    {
        Write("reports/coverage.xml", """<coverage><class filename="a.cs"><lines><line number="3" hits="0" /></lines></class></coverage>""");
        Write("reports/a.sarif", """
            { "version": "2.1.0", "runs": [{ "results": [
              { "level": "note", "message": { "text": "a hint" } },
              { "level": "error", "message": { "text": "a bug" } }
            ] }] }
            """);
        Write("reports/format.json", """
            [{ "FilePath": "a.cs", "FileChanges": [
              { "LineNumber": 1, "DiagnosticId": "IDE0055", "FormatDescription": "Fix formatting" },
              { "LineNumber": 2, "DiagnosticId": "WHITESPACE", "FormatDescription": "Fix whitespace" }
            ] }]
            """);

        Assert.Equal(expected, Assert.Single(await FindAsync(LoadTest(keys))).ToString());
    }

    [Fact]
    public async Task BuildTest_BuildsTheGivenProject_AndTakesWhatIsAskedFor()
    {
        var test = LoadTest(""" "type": "build", "project": "src/App.csproj", "configuration": "Release", "diagnostics": ["CS86*"] """);

        // The run already knows the result of this build, so nothing has to be built.
        var context = new BettererRunContext(Root);
        IReadOnlyList<BettererIssue> found = [new("a bug") { Rule = "CS8602" }, new("a hint") { Rule = "CA1822" }];
        await context.ShareAsync(
            new DotnetBuild(context.GetFullPath("src/App.csproj"), "Release", context.BaseDirectory), () => Task.FromResult(found));

        var result = (BettererIssues)await test.MeasureAsync(context);

        Assert.Equal("CS8602: a bug", Assert.Single(result.All).ToString());
    }

    [Theory]
    [InlineData(""" "exclude": ["gen/**"] """, "Test 'Todos': The key 'exclude' is unknown. Expected: type, pattern, ")]
    [InlineData(""" "report": "a.sarif" """, "Test 'Todos': The key 'report' is unknown. ")]
    [InlineData(""" "goalZero": true """, "Test 'Todos': The key 'goalZero' is unknown. ")]
    [InlineData(""" "baseDirectory": "src" """, "Test 'Todos': The key 'baseDirectory' is unknown. ")]
    [InlineData(""" "includes": "**/*.txt" """, "Test 'Todos': 'includes' must be a list of strings.")]
    [InlineData(""" "includes": ["**/*.txt", null] """, "Test 'Todos': 'includes' must be a list of strings.")]
    [InlineData(""" "includes": [] """, "Test 'Todos': The list of includes is empty.")]
    [InlineData(""" "excludes": [1] """, "Test 'Todos': 'excludes' must be a list of strings.")]
    [InlineData(""" "budget": "1" """, "Test 'Todos': 'budget' must be a whole number.")]
    [InlineData(""" "budget": 1.5 """, "Test 'Todos': 'budget' must be a whole number.")]
    [InlineData(""" "budget": -1 """, "Test 'Todos': 'budget' must be a whole number that is not negative.")]
    [InlineData(""" "goal": -1 """, "Test 'Todos': 'goal' must be a whole number that is not negative.")]
    [InlineData(""" "deadline": "30.06.2027" """, "Test 'Todos': 'deadline' must be a date such as 2027-06-30.")]
    [InlineData(""" "deadline": "2027-6-30" """, "Test 'Todos': 'deadline' must be a date such as 2027-06-30.")]
    [InlineData(""" "deadline": "2027-02-30" """, "Test 'Todos': 'deadline' must be a date such as 2027-06-30.")]
    [InlineData(""" "ignoreCase": "yes" """, "Test 'Todos': 'ignoreCase' must be true or false.")]
    [InlineData(""" "owner": 7 """, "Test 'Todos': 'owner' must be a string.")]
    [InlineData(""" "owner": "" """, "Test 'Todos': 'owner' must be a string that is not empty.")]
    public void MistakeInAKey_IsReported(string key, string expected) =>
        Assert.StartsWith(expected, MessageOf(ConfigWith($$""" "type": "regex", "pattern": "TODO", {{key}} """)));

    [Theory]
    [InlineData("", "Test 'Todos': 'type' is missing.")]
    [InlineData(""" "type": "teamcity" """, "Test 'Todos': 'teamcity' is not a type of test. Expected: regex, build, coverage, sarif, format.")]
    [InlineData(""" "type": "regex" """, "Test 'Todos': 'pattern' is missing.")]
    [InlineData(""" "type": "regex", "pattern": null """, "Test 'Todos': 'pattern' is missing.")]
    [InlineData(""" "type": "regex", "pattern": "(" """, "Test 'Todos': Invalid pattern '('")]
    [InlineData(""" "type": "regex", "pattern": "[\uD800-\uDFFF]" """, "Test 'Todos': ")] // half a character is no text
    [InlineData(""" "type": "regex", "pattern": "\bTODO\b" """, @"Test 'Todos': 'pattern' contains \b, which is a backspace in JSON. Write \\b ")]
    [InlineData(""" "type": "sarif", "report": "a.sarif", "levels": ["eror"] """, "Test 'Todos': 'eror' is not a level. Expected: none, note, warning, error.")]
    [InlineData(""" "type": "sarif", "report": "a.sarif", "levels": [] """, "Test 'Todos': The list of levels is empty.")]
    [InlineData(""" "type": "build", "diagnostics": ["CS8602;CS8603"] """, "Test 'Todos': 'CS8602;CS8603' is not a diagnostic ID.")]
    [InlineData(""" "type": "format", "report": "format.json", "diagnostics": [] """, "Test 'Todos': The list of diagnostics is empty.")]
    public void MistakeInATest_IsReported(string keys, string expected) => Assert.StartsWith(expected, MessageOf(ConfigWith(keys)));

    [Theory]
    [InlineData("", "")] // the text is up to .NET
    [InlineData("""{ "tests": """, "")]
    [InlineData("[]", "Expected an object.")]
    [InlineData("""{ "test": {} }""", "The key 'test' is unknown. Expected: $schema, results, tests.")]
    [InlineData("""{ "results": 1, "tests": {} }""", "'results' must be a string.")]
    [InlineData("""{ "results": "", "tests": {} }""", "'results' must be a string that is not empty.")]
    [InlineData("""{ "results": "\uD800", "tests": {} }""", "")]
    [InlineData("""{ "tests": [] }""", "'tests' must be an object.")]
    [InlineData("""{ "tests": { "X": "oops" } }""", "Test 'X': Expected an object.")]
    [InlineData("""{ "tests": { "X": null } }""", "Test 'X': Expected an object.")]
    [InlineData("""{ "tests": { " ": { "type": "build" } } }""", "Test ' ': ")]
    [InlineData("""{ "tests": { "X": { "type": "build" }, "X": { "type": "build" } } }""", "Duplicate property 'X'")]
    [InlineData("""{ "tests": { "X": { "type": "build", "project": "a", "project": "b" } } }""", "Duplicate property 'project'")]
    public void MistakeAtTheTop_IsReported(string config, string expected) => Assert.StartsWith(expected, MessageOf(config));

    // The schema is all that an editor knows. What the loader knows is in its messages about mistakes.
    [Fact]
    public void Schema_OffersExactlyWhatTheLoaderAccepts()
    {
        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "betterer.schema.json")))!;
        var types = schema["properties"]!["tests"]!["additionalProperties"]!["oneOf"]!.AsArray().Select(type => Resolve(type!)).ToList();
        var words = new Dictionary<string, string>
        {
            ["string"] = "a string", ["integer"] = "a whole number", ["boolean"] = "true or false", ["array"] = "a list of strings",
        };

        Assert.Equal($"The key '?' is unknown. Expected: {KeysOf(schema)}.", MessageOf("""{ "?": 1 }"""));
        Assert.EndsWith($"Expected: {string.Join(", ", types.Select(NameOf))}.", MessageOf(ConfigWith(""" "type": "?" """)));
        Assert.EndsWith(
            $"Expected: {string.Join(", ", schema["definitions"]!["sarif"]!["properties"]!["levels"]!["items"]!["enum"]!.AsArray())}.",
            MessageOf(ConfigWith(""" "type": "sarif", "report": "x", "levels": ["?"] """)));

        foreach (var type in types)
        {
            var required = type["required"]!.AsArray().Select(key => key!.GetValue<string>()).ToList();
            Assert.Equal($"Test 'Todos': The key '?' is unknown. Expected: {KeysOf(type)}.", MessageOfTestWith("?", "1"));

            foreach (var (key, rule) in type["properties"]!.AsObject())
            {
                var limits = Resolve(rule!);
                Assert.Equal($"Test 'Todos': '{key}' must be {words[limits["type"]?.GetValue<string>() ?? "string"]}.", MessageOfTestWith(key, "{}"));
                if (required.Contains(key))
                {
                    Assert.Equal($"Test 'Todos': '{key}' is missing.", MessageOfTestWith(key, "null"));
                }

                if ((limits["minimum"], limits["minLength"], limits["minItems"]) switch
                    {
                        ({ } number, _, _) => $"{number.GetValue<int>() - 1}",
                        (_, not null, _) => "\"\"",
                        (_, _, not null) => "[]",
                        _ => null,
                    } is { } tooSmall)
                {
                    Assert.StartsWith("Test 'Todos': ", MessageOfTestWith(key, tooSmall));
                }
            }

            // Besides this key, the test has only what its type requires.
            string MessageOfTestWith(string key, string value)
            {
                var others = required.Where(other => other != key).Select(other => $"\"{other}\": \"{(other == "type" ? NameOf(type) : "x")}\", ");
                return MessageOf(ConfigWith($"{string.Concat(others)} \"{key}\": {value}"));
            }
        }

        JsonNode Resolve(JsonNode rule) => rule["$ref"] is { } path ? schema["definitions"]![path.GetValue<string>().Split('/')[^1]]! : rule;

        static string NameOf(JsonNode type) => type["properties"]!["type"]!["const"]!.GetValue<string>();

        static string KeysOf(JsonNode rule) => string.Join(", ", rule["properties"]!.AsObject().Select(property => property.Key));
    }

    private static string ConfigWith(string keys) => $$"""{ "tests": { "Todos": { {{keys}} } } }""";

    private BettererTest LoadTest(string keys) => Assert.Single(BettererConfigFile.Load(Write("betterer.json", ConfigWith(keys))).Tests);

    /// <summary>What the loader says about a mistake, after the path of the file.</summary>
    private string MessageOf(string config)
    {
        var path = Write("betterer.json", config);
        var message = Assert.Throws<InvalidDataException>(() => BettererConfigFile.Load(path)).Message;
        Assert.StartsWith($"'{path}' is not valid. ", message);
        return message[$"'{path}' is not valid. ".Length..];
    }
}
