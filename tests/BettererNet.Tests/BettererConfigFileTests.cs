using System.Text.Json;
using System.Text.Json.Nodes;
using BettererNet.Cli;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererConfigFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<BettererFileIssues> Run(IBettererTest test) =>
        BettererFileIssuesSerializer.Instance.Deserialize((await test.RunAsync(null, new BettererRunContext())).Result);

    [Fact]
    public void Load_ParsesAllDeclarativeTypes()
    {
        var json = Write("betterer.json", """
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

        var (tests, results) = BettererConfigFile.Load(json);

        Assert.Equal(5, tests.Count);
        Assert.Equal(new[] { "Build", "Cov", "Fmt", "Sarif", "Todos" }, tests.Select(test => test.Name).OrderBy(name => name));
        Assert.EndsWith(".betterer.results", results);
    }

    [Fact]
    public async Task RegexTest_FromConfig_FindsMatches()
    {
        Write("src/a.cs", "// TODO one\n// TODO two\n");
        var json = Write("betterer.json", """
            { "tests": { "Todos": { "type": "regex", "pattern": "TODO", "includes": ["**/*.cs"] } } }
            """);

        var (tests, _) = BettererConfigFile.Load(json);
        var issues = await Run(Assert.Single(tests));

        Assert.Equal(2, issues.TotalCount);
    }

    [Fact]
    public async Task RegexTest_FromConfig_ExcludesBinObjByDefault()
    {
        Write("src/a.cs", "// TODO\n");
        Write("obj/generated.cs", "// TODO\n"); // generated build output must not be counted
        var json = Write("betterer.json", """
            { "tests": { "Todos": { "type": "regex", "pattern": "TODO", "includes": ["**/*.cs"] } } }
            """);

        var (tests, _) = BettererConfigFile.Load(json);
        var issues = await Run(Assert.Single(tests));

        Assert.Equal(1, issues.TotalCount);
    }

    [Fact]
    public async Task OwnerAndBudget_FromConfig_AreApplied()
    {
        // Two TODOs, but the budget is 1 — the test must fail (over budget) and carry the owner.
        Write("src/a.cs", "// TODO one\n// TODO two\n");
        var json = Write("betterer.json", """
            {
              "tests": {
                "Todos": {
                  "type": "regex", "pattern": "TODO", "includes": ["**/*.cs"],
                  "owner": "team-platform", "budget": 1
                }
              }
            }
            """);

        var (tests, _) = BettererConfigFile.Load(json);
        var summary = await Assert.Single(tests).RunAsync(null, new BettererRunContext());

        Assert.Equal("team-platform", summary.Owner);
        Assert.Equal(1, summary.Budget);
        Assert.True(summary.IsOverBudget);
        Assert.Equal(BettererRunStatus.Worse, summary.Status);
    }

    [Fact]
    public void UnknownType_Throws()
    {
        var json = Write("betterer.json", """{ "tests": { "X": { "type": "teamcity" } } }""");

        Assert.Throws<InvalidOperationException>(() => BettererConfigFile.Load(json));
    }

    [Fact]
    public void MissingRequiredField_Throws()
    {
        var json = Write("betterer.json", """{ "tests": { "X": { "type": "regex" } } }""");

        Assert.Throws<InvalidOperationException>(() => BettererConfigFile.Load(json));
    }

    [Fact]
    public void ResultsPath_ResolvedRelativeToConfig()
    {
        var json = Write("betterer.json", """{ "results": ".betterer.results", "tests": {} }""");

        var (_, results) = BettererConfigFile.Load(json);

        Assert.Equal(Path.Combine(_dir, ".betterer.results"), results);
    }

    [Fact]
    public void ResultsPath_DefaultsToTheDirectoryOfTheConfig()
    {
        var json = Write("tool/betterer.json", """{ "tests": {} }""");

        var (_, results) = BettererConfigFile.Load(json);

        Assert.Equal(Path.Combine(_dir, "tool", ".betterer.results"), results);
    }

    [Theory]
    [InlineData(""" "exclude": ["gen/**"] """, "Test 'Todos': unknown key 'exclude'. Expected: type, ")]
    [InlineData(""" "report": "a.sarif" """, "Test 'Todos': unknown key 'report'")]
    [InlineData(""" "includes": "**/*.txt" """, "Test 'Todos': 'includes' must be a list of strings.")]
    [InlineData(""" "excludes": [1] """, "Test 'Todos': 'excludes' must be a list of strings.")]
    [InlineData(""" "budget": "1" """, "Test 'Todos': 'budget' must be an integer.")]
    [InlineData(""" "budget": 1.5 """, "Test 'Todos': 'budget' must be an integer.")]
    [InlineData(""" "ignoreCase": "yes" """, "Test 'Todos': 'ignoreCase' must be true or false.")]
    [InlineData(""" "owner": 7 """, "Test 'Todos': 'owner' must be a string.")]
    public void MistakeInATest_IsReported(string setting, string expected)
    {
        var json = Write("betterer.json", $$"""{ "tests": { "Todos": { "type": "regex", "pattern": "TODO", {{setting}} } } }""");

        var error = Assert.Throws<InvalidOperationException>(() => BettererConfigFile.Load(json));

        Assert.StartsWith(expected, error.Message);
    }

    [Theory]
    [InlineData("""{ "test": {} }""", "unknown key 'test'")]
    [InlineData("""{ "results": 1, "tests": {} }""", "'results' must be a string")]
    public void MistakeAtTheTop_IsReported(string content, string expected)
    {
        var error = Assert.Throws<InvalidOperationException>(() => BettererConfigFile.Load(Write("betterer.json", content)));

        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public void DuplicateTestName_Throws()
    {
        const string test = """ "Todos": { "type": "regex", "pattern": "TODO" } """;

        Assert.ThrowsAny<JsonException>(() => BettererConfigFile.Load(Write("betterer.json", $$"""{ "tests": { {{test}}, {{test}} } }""")));
    }

    [Fact]
    public void Schema_OffersExactlyWhatTheLoaderAccepts()
    {
        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "betterer.schema.json")))!;
        Assert.Equal(KeysExpectedBy("""{ "?": 1 }"""), KeysOf(schema["properties"]!));

        foreach (var variant in schema["properties"]!["tests"]!["additionalProperties"]!["oneOf"]!.AsArray())
        {
            var type = variant!["$ref"]!.GetValue<string>().Split('/')[^1];
            var config = $$"""{ "tests": { "X": { "type": "{{type}}", "pattern": "x", "report": "x", "?": 1 } } }""";
            config = config.Replace(type == "regex" ? "\"report\": \"x\", " : "\"pattern\": \"x\", ", "");

            Assert.Equal(KeysExpectedBy(config), KeysOf(schema["definitions"]![type]!["properties"]!));
        }

        static IEnumerable<string> KeysOf(JsonNode properties) => properties.AsObject().Select(property => property.Key).Order();

        IEnumerable<string> KeysExpectedBy(string config)
        {
            var message = Assert.Throws<InvalidOperationException>(() => BettererConfigFile.Load(Write("betterer.json", config))).Message;
            return message.TrimEnd('.').Split("Expected: ")[1].Split(", ").Order();
        }
    }

    [Fact]
    public void LoadsJsoncWithCommentsAndTrailingCommas()
    {
        var json = Write("betterer.jsonc", """
            {
              // a comment
              "tests": {
                "Todos": { "type": "regex", "pattern": "TODO", "includes": ["**/*.cs"] },
              },
            }
            """);

        var (tests, _) = BettererConfigFile.Load(json);

        Assert.Single(tests);
    }

    [Fact]
    public void TestsNotObject_Throws()
    {
        var json = Write("betterer.json", """{ "tests": [] }""");

        Assert.Throws<InvalidOperationException>(() => BettererConfigFile.Load(json));
    }

    [Fact]
    public void TestEntryNotObject_Throws()
    {
        var json = Write("betterer.json", """{ "tests": { "X": "oops" } }""");

        Assert.Throws<InvalidOperationException>(() => BettererConfigFile.Load(json));
    }
}
