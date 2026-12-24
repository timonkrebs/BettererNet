using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using BettererNet.Cli;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererCliTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    private string ResultsPath => Path.Combine(_dir, BettererResultsFile.DefaultFileName);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private BettererCliOptions Options(bool update = false, int workers = 1, IBettererReporter? reporter = null, params string[] filters) => new()
    {
        ResultsPath = ResultsPath,
        Update = update,
        Workers = workers,
        Filters = filters,
        Reporter = reporter ?? new FakeReporter(),
    };

    private async Task Seed(string name, long value)
    {
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        file.Set(name, JsonValue.Create(value));
        await file.SaveAsync();
    }

    // Unless its runtime configuration allows it, a tool for .NET 10 does not start where only .NET 11 is installed.
    [Fact]
    public void Tool_MayRunOnANewerMajorVersionOfDotNet()
    {
        var config = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "betterernet.runtimeconfig.json")));

        Assert.Equal("Major", config?["runtimeOptions"]?["rollForward"]?.GetValue<string>());
    }

    private static IBettererTest Count(string name, long value) => BettererCountTest.Create(name, () => value);

    [Fact]
    public void Parse_ReadsCommandAndOptions()
    {
        var (command, options, error) = BettererCli.Parse(
            ["ci", "--results", "x.results", "--config", "x.json", "-f", "Foo", "--update", "--strict", "--silent"]);

        Assert.Null(error);
        Assert.Equal("ci", command);
        Assert.Equal("x.results", options.ResultsPath);
        Assert.Equal("x.json", options.ConfigPath);
        Assert.Equal(new[] { "Foo" }, options.Filters);
        Assert.True(options.Update);
        Assert.True(options.Strict);
        Assert.True(options.Silent);
    }

    [Fact]
    public void Parse_DefaultsToStart()
    {
        var (command, _, error) = BettererCli.Parse([]);

        Assert.Null(error);
        Assert.Equal("start", command);
    }

    [Fact]
    public void Parse_UnknownOption_ReturnsError()
    {
        var (_, _, error) = BettererCli.Parse(["--bogus"]);

        Assert.NotNull(error);
    }

    [Fact]
    public async Task Start_RecordsNewTests_AndReturnsZero()
    {
        var code = await BettererCli.StartAsync([Count("a", 3)], Options());

        Assert.Equal(0, code);
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.True(file.TryGet("a", out _));
    }

    [Fact]
    public async Task Start_FailsOnRegression_AndKeepsBaseline()
    {
        await Seed("a", 2);

        var code = await BettererCli.StartAsync([Count("a", 5)], Options());

        Assert.Equal(1, code);
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(2, file.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Start_Strict_NeverAcceptsRegressions()
    {
        await Seed("a", 3);

        var code = await BettererCli.StartAsync(
            [Count("a", 5)], new BettererCliOptions { ResultsPath = ResultsPath, Update = true, Strict = true, Reporter = new FakeReporter() });

        Assert.Equal(1, code);
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(3, file.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Start_Update_AcceptsRegression()
    {
        await Seed("a", 2);

        var code = await BettererCli.StartAsync([Count("a", 5)], Options(update: true));

        Assert.Equal(0, code);
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(5, file.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Ci_PassesWhenAllSame()
    {
        await Seed("a", 3);

        var code = await BettererCli.CiAsync([Count("a", 3)], Options());

        Assert.Equal(0, code);
    }

    [Fact]
    public async Task Ci_FailsOnNewResults_AndDoesNotWrite()
    {
        var code = await BettererCli.CiAsync([Count("a", 3)], Options());

        Assert.Equal(1, code);
        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task Ci_FailsWhenAResultImproved_AndNamesTheOutOfDateTest()
    {
        await Seed("a", 5);
        await Seed("b", 2);
        var reporter = new FakeReporter();

        var code = await BettererCli.CiAsync([Count("a", 3), Count("b", 2)], Options(reporter: reporter));

        // Nothing got worse, but the committed baseline no longer matches: `a` improved.
        Assert.Equal(1, code);
        Assert.False(reporter.Suite!.IsFailure);
        Assert.True(reporter.Suite.IsOutOfDate);
        Assert.Equal(new[] { "a" }, reporter.Suite.OutOfDateTests);

        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(5, file.Results["a"].GetValue<long>()); // read-only: the baseline is untouched
    }

    [Fact]
    public async Task Ci_PassesWhenAGoalIsMet_AndTheBaselineIsCurrent()
    {
        await Seed("a", 0);
        var reporter = new FakeReporter();

        // A test that met its goal reports Complete on every run; that alone must not fail CI.
        var code = await BettererCli.CiAsync([BettererCountTest.Create("a", () => 0, goal: 0)], Options(reporter: reporter));

        Assert.Equal(0, code);
        Assert.Equal(BettererRunStatus.Complete, Assert.Single(reporter.Suite!.Runs).Status);
        Assert.False(reporter.Suite.IsOutOfDate);
    }

    [Fact]
    public async Task Ci_FailsWhenAGoalIsMet_ButTheBaselineStillRecordsTheOldResult()
    {
        await Seed("a", 4);
        var reporter = new FakeReporter();

        var code = await BettererCli.CiAsync([BettererCountTest.Create("a", () => 0, goal: 0)], Options(reporter: reporter));

        Assert.Equal(1, code);
        Assert.Equal(new[] { "a" }, reporter.Suite!.OutOfDateTests);
    }

    [Fact]
    public async Task Ci_FailsOnRegression_WithoutCallingTheResultsFileOutOfDate()
    {
        await Seed("a", 2);
        var reporter = new FakeReporter();

        var code = await BettererCli.CiAsync([Count("a", 5)], Options(reporter: reporter));

        Assert.Equal(1, code);
        Assert.True(reporter.Suite!.IsFailure);
        Assert.False(reporter.Suite.IsOutOfDate); // a regression is never recorded, so nothing is pending
    }

    [Fact]
    public async Task Ci_FailsOnRegression_EvenIfTheGoalIsStillMet()
    {
        await Seed("a", 3);

        var code = await BettererCli.CiAsync([BettererCountTest.Create("a", () => 9, goal: 10)], Options());

        Assert.Equal(1, code);
    }

    [Fact]
    public async Task NothingToRun_IsNotASuccess()
    {
        Assert.Equal(2, await BettererCli.CiAsync([], Options()));
        Assert.Equal(2, await BettererCli.CiAsync([Count("alpha", 1)], Options(filters: "alhpa")));
        Assert.Equal(2, await BettererCli.StartAsync([Count("alpha", 1)], Options(filters: "!a")));
        Assert.Equal(2, await BettererCli.WatchAsync([], Options()));
        Assert.False(File.Exists(ResultsPath));
    }

    [Fact]
    public async Task RunAsync_ReturnsTwo_WhenTheInputIsAtFault()
    {
        Task<int> RunAsync(IBettererTest[] tests, params string[] args) => BettererCli.RunAsync(["ci", "--silent", "-r", ResultsPath, .. args], tests);

        Assert.Equal(2, await RunAsync([Count("a", 1)], "--filter", "("));
        Assert.Equal(2, await RunAsync([Count("a", 1), Count("a", 5)]));

        await File.WriteAllTextAsync(ResultsPath, "<<<<<<< HEAD\n");
        Assert.Equal(2, await RunAsync([Count("a", 1)]));
        Assert.Equal(2, await BettererCli.RunAsync(["results", "-r", ResultsPath], []));
        Assert.Equal(2, await BettererCli.RunAsync(["merge", ResultsPath, ResultsPath], []));
    }

    private async Task<string> ResultsAsync(IBettererTest[] tests, params string[] filters)
    {
        var output = new StringWriter();
        Assert.Equal(0, await BettererCli.ResultsAsync(tests, Options(filters: filters), output));
        return output.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    private async Task SaveAsync(params (string Name, JsonNode Result)[] results)
    {
        var file = BettererResultsFile.Create(ResultsPath);
        foreach (var (name, result) in results)
        {
            file.Set(name, result);
        }

        await file.SaveAsync();
    }

    [Fact]
    public async Task Results_ShowRulesFilesAndOwner()
    {
        var warnings = new BettererFileIssues()
            .Add("Program.cs", line: 1, column: 1, length: 4, "TODO")
            .Add("src/A.cs", line: 1, column: 1, length: 1, "CS8602: Dereference of a possibly null reference.")
            .Add("src/A.cs", line: 2, column: 1, length: 1, "CS8602: Dereference of a possibly null reference.")
            .Add("src/A.cs", line: 3, column: 1, length: 1, "CS0219: The variable 'a' is assigned but its value is never used")
            .Add("src/B.cs", line: 1, column: 1, length: 1, "CS0219: The variable 'b' is assigned but its value is never used")
            .Add("src/B.cs", line: 2, column: 1, length: 1, "CS0219: The variable 'c' is assigned but its value is never used");
        await SaveAsync(
            ("Clean", new JsonObject()),
            ("Layering", new JsonArray("App.Order", "App.Cart")),
            ("Size", 120),
            ("Warnings", BettererFileIssuesSerializer.Instance.Serialize(warnings)!));

        var output = await ResultsAsync([Count("Warnings", 0).WithOwnership("@platform-team", budget: 50)]);

        // A rule whose messages differ is listed without a message.
        Assert.Equal($"""
            Results file: {ResultsPath}
            Tracked tests: 4
              - Clean: 0 issue(s) across 0 file(s)
              - Layering: 2 issue(s)
                  Most affected:
                    2  App
                    1    Cart
                    1    Order
              - Size: 120
              - Warnings (owner: @platform-team): 6 issue(s) across 3 file(s), budget: 50
                  Most frequent:
                    3  CS0219
                    2  CS8602: Dereference of a possibly null reference.
                    1  TODO
                  Most affected:
                    5  src
                    3    A.cs
                    2    B.cs
                    1  Program.cs
            """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public async Task Results_ShowTheLargestNumbersOnly()
    {
        // The module M03 has three files with an issue of the rule R03, and so on.
        var issues = new BettererFileIssues();
        for (var module = 1; module <= 11; module++)
        {
            for (var file = 1; file <= module; file++)
            {
                var text = module == 11 ? new string('x', 200) : "The same";
                issues.Add($"src/App/M{module:D2}/{file}.cs", line: 1, column: 1, length: 1, $"R{module:D2}: {text}\nDetails {file}");
            }
        }

        await SaveAsync(("Warnings", BettererFileIssuesSerializer.Instance.Serialize(issues)!));

        // `src` has nothing but `App`, and the only file of `M01` is among the 67 others.
        Assert.EndsWith($"""
              - Warnings: 66 issue(s) across 66 file(s)
                  Most frequent:
                    11  R11: {new string('x', 95)}...
                    10  R10: The same
                     9  R09: The same
                     8  R08: The same
                     7  R07: The same
                     6  R06: The same
                     5  R05: The same
                     4  R04: The same
                     3  R03: The same
                     2  R02: The same
                    ... and 1 more
                  Most affected:
                    66  src/App
                    11    M11
                    10    M10
                     9    M09
                     8    M08
                     7    M07
                     6    M06
                     5    M05
                     4    M04
                     3    M03
                    ... and 67 more
            """.ReplaceLineEndings("\n"), await ResultsAsync([]));
    }

    [Fact]
    public async Task Results_OfCustomTests_MayHaveAnyShape()
    {
        await SaveAsync(
            ("Files", new JsonObject { ["src/a.cs"] = new JsonArray("Too long", "", 3, null, new JsonObject { ["line"] = "5" }), ["src/b.cs"] = 1 }),
            ("Numbers", new JsonArray(1, 2)),
            ("Text", "ok"));

        Assert.EndsWith("""
              - Files: 5 issue(s) across 2 file(s)
                  Most frequent:
                    1  Too long
                  Most affected:
                    5  src/a.cs
              - Numbers: 2 issue(s)
              - Text: "ok"
            """.ReplaceLineEndings("\n"), await ResultsAsync([]));
    }

    [Fact]
    public async Task Results_CanBeFiltered()
    {
        await SaveAsync(("alpha", 1), ("beta", 2));

        Assert.EndsWith("Tracked tests: 1\n  - beta: 2", await ResultsAsync([], "!alpha"));
        Assert.Equal(2, await BettererCli.ResultsAsync([], Options(filters: "gamma"), new StringWriter()));
    }

    [Fact]
    public async Task Cache_IsDiscarded_WhenTheConfigChanges()
    {
        var runs = 0;
        var configPath = Path.Combine(_dir, "betterer.json");
        var test = new BettererTest<long>("a", () => { runs++; return 1; }, BettererConstraints.Smaller, fingerprint: () => "inputs");
        Task<int> StartAsync() => BettererCli.StartAsync([test], new BettererCliOptions
        {
            ResultsPath = ResultsPath,
            ConfigPath = configPath,
            CachePath = Path.Combine(_dir, BettererCache.DefaultFileName),
            Reporter = new FakeReporter(),
        });

        await File.WriteAllTextAsync(configPath, """{ "pattern": "TODO" }""");
        await StartAsync();
        await StartAsync();
        Assert.Equal(1, runs);

        // A fingerprint covers the scanned files, but not what the test looks for in them.
        await File.WriteAllTextAsync(configPath, """{ "pattern": "FIXME" }""");
        await StartAsync();
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task Sarif_HasTheCurrentLines_DespiteTheCache()
    {
        var source = Path.Combine(_dir, "A.cs");
        var sarif = Path.Combine(_dir, "out.sarif");
        var test = BettererRegexTest.Create("Todos", "TODO", ["*.cs"], baseDirectory: _dir);
        Task<int> StartAsync(string? sarifPath = null) => BettererCli.StartAsync([test], new BettererCliOptions
        {
            ResultsPath = ResultsPath,
            CachePath = Path.Combine(_dir, BettererCache.DefaultFileName),
            SarifPath = sarifPath,
            Silent = true,
        });

        await File.WriteAllTextAsync(source, "// TODO");
        await StartAsync();

        // The issue only moved, so the results file keeps its old line, and the cache skips the test from now on.
        await File.WriteAllTextAsync(source, "\n\n// TODO");
        await StartAsync();

        Assert.Equal(0, await StartAsync(sarif));
        Assert.Contains("\"startLine\": 3", await File.ReadAllTextAsync(sarif));
    }

    [Fact]
    public async Task Start_RecordsImprovements_SoNothingIsOutOfDate()
    {
        await Seed("a", 5);
        var reporter = new FakeReporter();

        var code = await BettererCli.StartAsync([Count("a", 3)], Options(reporter: reporter));

        Assert.Equal(0, code);
        Assert.False(reporter.Suite!.IsOutOfDate);
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(3, file.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Filter_RunsOnlyMatchingTests()
    {
        await BettererCli.StartAsync([Count("alpha", 1), Count("beta", 1)], Options(filters: "alpha"));

        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.True(file.TryGet("alpha", out _));
        Assert.False(file.TryGet("beta", out _));
    }

    [Fact]
    public async Task Filter_Negation_ExcludesTests()
    {
        await BettererCli.StartAsync([Count("alpha", 1), Count("beta", 1)], Options(filters: "!beta"));

        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.True(file.TryGet("alpha", out _));
        Assert.False(file.TryGet("beta", out _));
    }

    [Fact]
    public void Parse_ReadsWorkers()
    {
        var (_, options, error) = BettererCli.Parse(["start", "--workers", "4"]);

        Assert.Null(error);
        Assert.Equal(4, options.Workers);
    }

    [Fact]
    public void Parse_InvalidWorkers_ReturnsError()
    {
        var (_, _, error) = BettererCli.Parse(["--workers", "zero"]);

        Assert.NotNull(error);
    }

    [Fact]
    public async Task Workers_RunsAllTestsCorrectly()
    {
        var tests = Enumerable.Range(0, 10).Select(i => Count($"t{i:D2}", i)).ToArray();

        var code = await BettererCli.StartAsync(tests, Options(workers: 4));

        Assert.Equal(0, code);
        var file = await BettererResultsFile.LoadAsync(ResultsPath);
        Assert.Equal(10, file.Results.Count);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(i, file.Results[$"t{i:D2}"].GetValue<long>());
        }
    }

    [Fact]
    public async Task Merge_CombinesResultsFiles()
    {
        var oursPath = Path.Combine(_dir, "ours.results");
        var theirsPath = Path.Combine(_dir, "theirs.results");
        var ours = BettererResultsFile.Create(oursPath);
        ours.Set("a", JsonValue.Create(3L));
        await ours.SaveAsync();
        var theirs = BettererResultsFile.Create(theirsPath);
        theirs.Set("a", JsonValue.Create(5L));
        await theirs.SaveAsync();

        var code = await BettererCli.MergeAsync(["merge", oursPath, theirsPath]);

        Assert.Equal(0, code);
        var merged = await BettererResultsFile.LoadAsync(oursPath);
        Assert.Equal(3, merged.Results["a"].GetValue<long>());
    }

    [Fact]
    public async Task Merge_WithThreeFiles_UsesTheFirstAsTheBase()
    {
        async Task<string> WriteAsync(string name, double value)
        {
            var file = BettererResultsFile.Create(Path.Combine(_dir, name));
            file.Set("coverage", JsonValue.Create(value));
            await file.SaveAsync();
            return file.Path;
        }

        var oursPath = await WriteAsync("ours", 80);
        var code = await BettererCli.MergeAsync(["merge", await WriteAsync("base", 70.5), oursPath, await WriteAsync("theirs", 90)]);

        Assert.Equal(0, code);
        Assert.Equal(90, (await BettererResultsFile.LoadAsync(oursPath)).Results["coverage"].GetValue<double>());
    }

    [Fact]
    public void Init_CreatesAConfigTheLoaderAccepts()
    {
        BettererCli.Init(_dir);

        var (tests, results) = BettererConfigFile.Load(Path.Combine(_dir, "betterer.json"));

        Assert.Single(tests);
        Assert.Equal(ResultsPath, results);
    }

    [Fact]
    public void Init_Automerge_WritesGitAttributes()
    {
        var code = BettererCli.Init(_dir, automerge: true);

        Assert.Equal(0, code);
        Assert.True(File.Exists(Path.Combine(_dir, "betterer.json")));
        Assert.Contains("merge=betterer", File.ReadAllText(Path.Combine(_dir, ".gitattributes")));
    }

    [Theory]
    [InlineData("github", "::error title=Betterer (Notizen),file=tool/Größe.cs,line=1,col=4::TODO für später")]
    [InlineData("azure", "##vso[task.logissue type=error;sourcepath=tool/Größe.cs;linenumber=1;columnnumber=4;]Betterer (Notizen): TODO für später")]
    public async Task CiReporters_WriteUtf8(string reporter, string expected)
    {
        Directory.CreateDirectory(Path.Combine(_dir, ".git"));
        var tool = Directory.CreateDirectory(Path.Combine(_dir, "tool")).FullName;
        await File.WriteAllTextAsync(Path.Combine(tool, "Größe.cs"), "// TODO für später");
        await File.WriteAllTextAsync(Path.Combine(tool, ".betterer.results"), """{ "version": 2, "results": { "Notizen": {} } }""");
        await File.WriteAllTextAsync(
            Path.Combine(tool, "betterer.json"), """{ "tests": { "Notizen": { "type": "regex", "pattern": "TODO.*", "includes": ["**/*.cs"] } } }""");

        var startInfo = new ProcessStartInfo(
            "dotnet", [Path.Combine(AppContext.BaseDirectory, "betterernet.dll"), "ci", "--config", "tool/betterer.json", "--reporter", reporter])
        {
            WorkingDirectory = _dir,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        startInfo.Environment.Remove("AGENT_TEMPDIRECTORY");
        startInfo.Environment.Remove("GITHUB_STEP_SUMMARY");
        using var process = Process.Start(startInfo)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.Equal(expected, output.TrimEnd());
        Assert.Equal(1, process.ExitCode);
    }

    [Theory]
    [InlineData("azure")]
    [InlineData("console")]
    [InlineData("silent")]
    public void Parse_KnowsReporter(string name)
    {
        var (_, options, error) = BettererCli.Parse(["ci", "--reporter", name]);

        Assert.Null(error);
        Assert.Equal(name, options.ReporterName);
    }

    [Fact]
    public void Parse_ReadsReporter()
    {
        var (_, options, error) = BettererCli.Parse(["ci", "--reporter", "github"]);

        Assert.Null(error);
        Assert.Equal("github", options.ReporterName);
    }

    [Fact]
    public void Parse_UnknownReporter_ReturnsError()
    {
        var (_, _, error) = BettererCli.Parse(["--reporter", "teamcity"]);

        Assert.NotNull(error);
    }

    [Fact]
    public void Parse_Reporter_IsCaseInsensitive()
    {
        var (_, options, error) = BettererCli.Parse(["--reporter", "GitHub"]);

        Assert.Null(error);
        Assert.Equal("github", options.ReporterName);
    }

    [Fact]
    public void Parse_ReadsSarifPath()
    {
        var (_, options, error) = BettererCli.Parse(["ci", "--sarif", "out.sarif"]);

        Assert.Null(error);
        Assert.Equal("out.sarif", options.SarifPath);
    }

    [Fact]
    public void Parse_ReadsCacheFlagAndPath()
    {
        var (_, withFlag, flagError) = BettererCli.Parse(["ci", "--cache"]);
        Assert.Null(flagError);
        Assert.Equal(BettererCache.DefaultFileName, withFlag.CachePath);

        var (_, withPath, pathError) = BettererCli.Parse(["ci", "--cache-path", "x.cache"]);
        Assert.Null(pathError);
        Assert.Equal("x.cache", withPath.CachePath);
    }

    [Fact]
    public void Parse_ReadsMarkdownPath()
    {
        var (_, options, error) = BettererCli.Parse(["ci", "--markdown", "betterer.md"]);

        Assert.Null(error);
        Assert.Equal("betterer.md", options.MarkdownPath);
    }

    [Fact]
    public void Parse_ReadsHistoryPath()
    {
        var (_, options, error) = BettererCli.Parse(["start", "--history", "history.json"]);

        Assert.Null(error);
        Assert.Equal("history.json", options.HistoryPath);
    }

    private sealed class FakeReporter : IBettererReporter
    {
        public BettererSuiteSummary? Suite { get; private set; }

        public void ReportRun(BettererRunSummary run)
        {
        }

        public void ReportSuite(BettererSuiteSummary suite) => Suite = suite;
    }
}
