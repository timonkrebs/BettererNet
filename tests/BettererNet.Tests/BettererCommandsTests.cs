using System.Diagnostics;
using System.Globalization;
using System.Threading.Channels;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererCommandsTests : TestInDirectory
{
    private const string Todos = """{ "tests": { "TODOs": { "type": "regex", "pattern": "TODO" } } }""";

    private const string Removed = "Removed the results of 1 test(s) that do not exist any more: Old.";

    private const string CanBeRemoved =
        "The results file has results of 1 test(s) that do not exist any more: Old. " +
        "If you do not need them, run `betterernet start --update` to remove them.";

    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    // Only the tests about scripts set this.
    private string? _script;

    private Task<int> CallAsync(string args, params BettererTest[] tests) =>
        new BettererCommands(tests, _output, _error, Root, _script).RunAsync(args.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static BettererTest Number(string name, double value) => new(name, _ => value);

    /// <summary>Write a results file. Returns its text.</summary>
    private string Record(string file, params (string Test, double Value)[] results)
    {
        BettererResultsFile.Write(PathOf(file), results.ToDictionary(result => result.Test, BettererResult (result) => new BettererNumber(result.Value)));
        return File.ReadAllText(PathOf(file));
    }

    private string Git(string args)
    {
        using var git = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = Root, RedirectStandardOutput = true })!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        return output.TrimEnd();
    }

    [Theory]
    [InlineData("", null, 3.0, 0, 3.0)] // start is the default
    [InlineData("start", null, 3.0, 0, 3.0)]
    [InlineData("start", 5.0, 3.0, 0, 3.0)]
    [InlineData("start", 2.0, 5.0, 1, 2.0)]
    [InlineData("start --update", 2.0, 5.0, 0, 5.0)]
    [InlineData("start --update --strict", 3.0, 5.0, 1, 3.0)]
    public async Task Start_RecordsWhatIsNotWorse_OrAccepted(string args, double? before, double now, int exitCode, double? after)
    {
        if (before is { } value)
        {
            Record(ResultsPath, ("a", value));
        }

        Assert.Equal(exitCode, await CallAsync(args, Number("a", now)));

        Assert.Equal(after, Recorded("a")?.Size);
        Assert.DoesNotContain("out of date", _output.ToString());
    }

    [Theory]
    [InlineData(3.0, 3.0, null, 0, false)]
    [InlineData(null, 3.0, null, 1, true)]
    [InlineData(5.0, 3.0, null, 1, true)]
    [InlineData(2.0, 5.0, null, 1, false)] // there is nothing to commit, because a regression is not recorded
    [InlineData(3.0, 9.0, 10.0, 1, false)] // worse, although it still meets the goal
    [InlineData(0.0, 0.0, 0.0, 0, false)] // it met the goal before
    [InlineData(4.0, 0.0, 0.0, 1, true)]
    public async Task Ci_FailsUnlessTheResultIsTheRecordedOne(double? recorded, double now, double? goal, int exitCode, bool isOutOfDate)
    {
        var before = recorded is { } value ? Record(ResultsPath, ("a", value)) : null;

        Assert.Equal(exitCode, await CallAsync("ci", Number("a", now) with { Goal = goal }));

        Assert.Equal(isOutOfDate, _output.ToString().Contains("The results file is out of date for 1 test(s): a. Run `betterernet start` and commit"));
        Assert.Equal(before, File.Exists(ResultsPath) ? File.ReadAllText(ResultsPath) : null);
    }

    // Without its options, the command would record something else.
    [Fact]
    public async Task Ci_NamesTheCommandThatRecords_WithTheFilesItWasGiven()
    {
        Write("my app/betterer.json", Todos);
        Write("my app/A.cs", "// TODO");

        Assert.Equal(1, await new BettererCommands([], _output, _error, Root, isLocalTool: true).RunAsync(["ci", "-c", "my app/betterer.json", "-r", "my x.results"]));

        Assert.Contains("Run `dotnet betterernet start --config \"my app/betterer.json\" --results \"my x.results\"` and commit", _output.ToString());
    }

    [Theory]
    [InlineData("start", 3, 0, CanBeRemoved)]
    [InlineData("ci", 3, 0, CanBeRemoved)] // nothing got worse
    [InlineData("start --update --strict", 3, 0, CanBeRemoved)]
    [InlineData("start --update", 3, 0, Removed)]
    [InlineData("start --update", 11, 1, Removed)] // over budget
    [InlineData("start", 5, 1, null)] // --update would also accept this
    [InlineData("ci", 2, 1, null)] // out of date
    [InlineData("start --filter New", 3, 0, null)]
    [InlineData("start --filter New --update", 3, 0, null)]
    public async Task ResultsOfATestThatIsGone_StayUntilAnUpdate(string args, double now, int exitCode, string? message)
    {
        Record(ResultsPath, ("New", 3), ("Old", 1), ("Skipped", 1));

        Assert.Equal(exitCode, await CallAsync(args, Number("New", now) with { Budget = 10 }, Number("Skipped", 2) with { IsSkipped = true }));

        Assert.Equal(message, _output.ToString().ReplaceLineEndings("\n").Split('\n').SingleOrDefault(line => line.Contains("Old")));
        Assert.Equal(message == Removed ? ["New", "Skipped"] : ["New", "Old", "Skipped"], BettererResultsFile.Read(ResultsPath).Keys);
    }

    // The next one can take minutes.
    [Fact]
    public async Task ATest_IsReportedAsSoonAsItIsDone()
    {
        var before = string.Empty;

        await CallAsync("start", Number("a", 1), new BettererTest("b", _ => (before = _output.ToString()).Length));

        Assert.Equal("  [new] a: 1", before.TrimEnd());
    }

    [Theory]
    [InlineData("--filter alpha", "alpha")]
    [InlineData("--filter !beta", "alpha gamma")]
    [InlineData("--filter ^a --filter ^b", "alpha beta")]
    [InlineData("--filter a$ --filter !^b --filter !^g", "alpha")]
    public async Task Filters_SelectTests_AndRecordedResults(string filters, string expected)
    {
        Assert.Equal(0, await CallAsync($"start {filters}", Number("alpha", 1), Number("beta", 2), Number("gamma", 3)));
        Assert.Equal(expected.Split(' '), BettererResultsFile.Read(ResultsPath).Keys);

        Record(ResultsPath, ("alpha", 1), ("beta", 2), ("gamma", 3));
        Assert.Equal(0, await CallAsync($"results {filters}"));
        Assert.Equal(expected.Split(' '), _output.ToString().Split("\n  - ")[1..].Select(result => result.Split(':')[0]));
    }

    // In Turkish, I is not the capital letter of i.
    [Fact]
    public async Task Filters_MeanTheSameOnEveryMachine()
    {
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR"); // only until this method ends, because it is async

        Assert.Equal(0, await CallAsync("start --filter (?i)TITLE", Number("title", 1)));
    }

    [Theory]
    [InlineData("ci --filter alhpa", "No test matches --filter alhpa.")]
    [InlineData("start --filter !a", "No test matches --filter !a.")]
    [InlineData("results --filter alpha", "No test matches --filter alpha.")] // it is not recorded
    [InlineData("ci --filter (", "Invalid pattern '(' at offset 1.")]
    [InlineData("ci --config missing.json", "Could not find file")]
    [InlineData("start --config MyTests.dll", "Compiled configurations are gone.")]
    public async Task ACommandThatCannotDoItsWork_SaysWhy(string args, string expected)
    {
        Assert.Equal(2, await CallAsync(args, Number("alpha", 1)));

        Assert.StartsWith(expected, _error.ToString());
        Assert.Empty(Directory.GetFiles(Root));
    }

    [Theory]
    [InlineData("start")]
    [InlineData("ci")]
    [InlineData("precommit")]
    public async Task NothingToRun_IsNotASuccess(string command)
    {
        Assert.Equal(2, await CallAsync(command));
        Assert.StartsWith($"There is no betterer.json in {Root}.", _error.ToString());

        var config = Write("betterer.json", "{}");
        Assert.Equal(2, await CallAsync(command));
        Assert.EndsWith($"'{config}' defines no tests.", _error.ToString().TrimEnd());
    }

    [Theory]
    [InlineData("betterer.json")]
    [InlineData("betterer.jsonc")]
    public async Task TheConfiguration_IsFoundByItsName(string name)
    {
        Write(name, Todos);
        Write("A.cs", "// TODO");

        Assert.Equal(0, await CallAsync("start"));

        Assert.Equal(1, Recorded("TODOs")?.Size);
    }

    [Fact]
    public async Task ANameThatIsUsedTwice_IsAnError()
    {
        Assert.Equal(2, await CallAsync("start", Number("a", 1), Number("a", 5)));

        Assert.StartsWith("Test names must be unique, but 'a' is used more than once.", _error.ToString());
    }

    [Theory]
    [InlineData("start --update")]
    [InlineData("ci")]
    [InlineData("results")]
    [InlineData("merge .betterer.results other")]
    [InlineData("merge other .betterer.results")]
    [InlineData("merge .betterer.results other other")]
    public async Task ADamagedResultsFile_IsNotReplaced(string args)
    {
        Write(".betterer.results", "<<<<<<< HEAD");
        var other = Record("other", ("a", 1));

        Assert.Equal(2, await CallAsync(args, Number("a", 1)));

        Assert.StartsWith($"'{ResultsPath}' contains conflict markers.", _error.ToString());
        Assert.Equal(("<<<<<<< HEAD", other), (File.ReadAllText(ResultsPath), File.ReadAllText(PathOf("other"))));
    }

    [Fact]
    public async Task Results_ShowWhatIsRecorded_WithoutRunningATest()
    {
        Write("betterer.json", """{ "tests": { "TODOs": { "type": "regex", "pattern": "TODO", "owner": "@platform-team", "budget": 50 } } }""");
        Write(".betterer.results", """{ "version": "3", "results": { "Size": 120, "TODOs": { "src/A.cs": [{ "line": 1, "message": "TODO" }] } } }""");

        Assert.Equal(0, await CallAsync("results"));

        Assert.Equal(
            $"""
            Results file: {ResultsPath}
            Tracked tests: 2
              - Size (no test): 120
              - TODOs (owner: @platform-team): 1 issue(s) across 1 file(s), budget: 50
                  Most frequent:
                    1  TODO
                  Most affected:
                    1  src/A.cs
            """,
            _output.ToString().TrimEnd(),
            ignoreLineEndingDifferences: true);
    }

    [Fact]
    public async Task Results_WithoutATest_AreMarked_UnlessTheyCanBelongToATestProject()
    {
        Record(ResultsPath, ("Size", 120));
        await ShowsAsync("Size", "results"); // there is no configuration
        await ShowsAsync("Size (no test)", "results", Number("a", 1)); // of a script

        Write("betterer.json", """{ "tests": {} }"""); // the last test is gone
        await ShowsAsync("Size (no test)", "results");
        await ShowsAsync("Size", "results --results .betterer.results");

        async Task ShowsAsync(string expected, string args, params BettererTest[] tests)
        {
            Assert.Equal(0, await CallAsync(args, tests));
            Assert.EndsWith($"  - {expected}: 120", _output.ToString().TrimEnd());
        }
    }

    [Fact]
    public async Task Results_MayBeEmpty()
    {
        Assert.Equal(0, await CallAsync("results"));

        Assert.EndsWith("Tracked tests: 0", _output.ToString().TrimEnd());
    }

    [Fact]
    public async Task Merge_WritesTheFirstOfTwoVersions()
    {
        Record("ours", ("a", 3));
        var theirs = Record("theirs", ("a", 5), ("b", 1));

        Assert.Equal(0, await CallAsync("merge ours theirs"));

        Assert.Equal(Record("expected", ("a", 3), ("b", 1)), File.ReadAllText(PathOf("ours")));
        Assert.Equal(theirs, File.ReadAllText(PathOf("theirs")));
    }

    // Without the base, nobody would know that a bigger number is better here.
    [Fact]
    public async Task Merge_TakesTheFirstOfThreeFilesForTheBase()
    {
        var origin = Record("base", ("coverage", 70.5));
        Record("ours", ("coverage", 80));
        Record("theirs", ("coverage", 90));

        Assert.Equal(0, await CallAsync("merge base ours theirs"));

        Assert.Equal(Record("expected", ("coverage", 90)), File.ReadAllText(PathOf("ours")));
        Assert.Equal(origin, File.ReadAllText(PathOf("base")));
    }

    // A typo must not pass for a branch that removed all tests.
    [Theory]
    [InlineData("merge ours missing")]
    [InlineData("merge base ours missing")]
    [InlineData("merge missing ours base")] // what one of them fixed would come back
    public async Task Merge_WithAFileThatDoesNotExist_Fails(string args)
    {
        var ours = Record("ours", ("a", 1));
        Record("base", ("a", 1));

        Assert.Equal(2, await CallAsync(args));

        Assert.Equal(ours, File.ReadAllText(PathOf("ours")));
    }

    [Fact]
    public async Task PathsOnTheCommandLine_StartInTheCurrentDirectory()
    {
        Directory.CreateDirectory(PathOf(".git"));
        Write("app/betterer.json", """{ "results": "other.results", "tests": { "TODOs": { "type": "regex", "pattern": "TODO" } } }""");
        Write("app/A.cs", "// TODO");

        Assert.Equal(0, await CallAsync("start -c app/betterer.json -r out/my.results --sarif out/my.sarif --markdown out/my.md"));

        Assert.Equal(["my.md", "my.results", "my.sarif"], Directory.GetFiles(PathOf("out")).Select(Path.GetFileName).Order());
        Assert.Equal("A.cs", ((BettererIssues)BettererResultsFile.Read(PathOf("out/my.results"))["TODOs"]).All[0].File);
        Assert.Contains("\"app/A.cs\"", File.ReadAllText(PathOf("out/my.sarif"))); // from the root of the repository
        Assert.Equal(2, Directory.GetFiles(PathOf("app")).Length);
    }

    [Theory]
    [InlineData("--sarif")]
    [InlineData("--markdown")]
    public async Task AReportThatCannotBeWritten_IsAnError(string option)
    {
        Directory.CreateDirectory(PathOf("folder"));

        Assert.Equal(2, await CallAsync($"ci {option} folder", Number("a", 1)));

        Assert.Contains(PathOf("folder"), _error.ToString());
    }

    [Fact]
    public async Task Precommit_AddsTheResultsFile_UnlessATestFails()
    {
        Git("init --quiet");
        Assert.Equal(0, await CallAsync("precommit", Number("a", 1) with { IsSkipped = true })); // without a results file

        Write("app/A.cs", "// TODO");
        Write("app/betterer.json", Todos);
        Write("app/.betterer.results", """{ "version": "3", "results": { "TODOs": [] } }""");

        Assert.Equal(1, await CallAsync("precommit --config app/betterer.json"));
        Assert.Empty(Git("ls-files"));

        Assert.Equal(0, await CallAsync("precommit --config app/betterer.json --update"));
        Assert.Equal("app/.betterer.results", Git("ls-files"));
    }

    [Theory]
    [InlineData("precommit", "`git add -- ")]
    [InlineData("init --automerge", "`git config merge.betterer.driver ")]
    public async Task AFailureOfGit_IsAnError(string args, string expected)
    {
        Write(".git", "damaged");

        Assert.Equal(2, await CallAsync(args, Number("a", 1)));

        Assert.StartsWith(expected, _error.ToString());
        Assert.EndsWith("` failed.", _error.ToString().TrimEnd());
    }

    [Theory]
    [InlineData("init", null)]
    [InlineData("init --config app/my.json", null)]
    [InlineData("init", "app/betterer.cs")]
    public async Task Init_NamesTheCommandThatRunsTheNewTest(string args, string? script)
    {
        Write("app/A.cs", "// TODO");
        _script = script is null ? null : PathOf(script);

        Assert.Equal(0, await CallAsync(args));

        var program = script is null ? "betterernet" : $"dotnet {script} --";
        Assert.Equal(0, await CallAsync(_output.ToString().Split($"Next: {program} ")[1].TrimEnd()));
        Assert.Contains("[new] No TODOs: 1", _output.ToString());
    }

    [Theory]
    [InlineData("betterer.json")]
    [InlineData("betterer.jsonc")] // the other name would take precedence over it
    public async Task Init_KeepsWhatIsThere(string config)
    {
        Write(config, Todos);

        Assert.Equal(0, await CallAsync("init"));

        Assert.StartsWith($"{PathOf(config)} already exists.", _output.ToString());
        Assert.Equal([PathOf(config)], Directory.GetFiles(Root));
        Assert.Equal(Todos, File.ReadAllText(PathOf(config)));
    }

    [Theory]
    [InlineData("init --automerge", ".betterer.results")]
    [InlineData("init --automerge --config app/betterer.json", "app/.betterer.results")]
    [InlineData("init --automerge --config custom.json", "baseline/custom.results")]
    [InlineData("init --automerge --config custom.json", "my results.json")]
    [InlineData("init --automerge --results tests.results", "tests.results")]
    public async Task Init_Automerge_LetsGitMergeTheResults_AlsoIfItRunsTwice(string args, string results)
    {
        Git("init --quiet");
        Write("app/betterer.json", Todos);
        Write("custom.json", $$"""{ "results": "{{results}}" }""");
        var attributes = Path.Combine(Path.GetDirectoryName(PathOf(results))!, ".gitattributes");

        Assert.Equal(0, await CallAsync(args));
        var written = File.ReadAllText(attributes).ReplaceLineEndings("\r\n"); // as git checks it out on Windows
        File.WriteAllText(attributes, written);
        Assert.Equal(0, await CallAsync(args));

        Assert.Equal(written, File.ReadAllText(attributes));
        Assert.Equal($"{results}: merge: betterer", Git($"check-attr merge -- \"{results}\""));
        Assert.Equal("betterernet merge %O %A %B", Git("config merge.betterer.driver"));
    }

    // Everybody has to run it, also where a script defines the tests. So it must not add one.
    [Fact]
    public async Task Init_Automerge_AddsNothingButTheAttribute()
    {
        Git("init --quiet");
        Write(".gitattributes", "*.cs text");

        Assert.Equal(0, await CallAsync("init --automerge"));

        Assert.Equal([PathOf(".gitattributes")], Directory.GetFiles(Root));
        Assert.Equal("*.cs text\n.betterer.results merge=betterer\n", File.ReadAllText(PathOf(".gitattributes")));
    }

    // Git runs the command at the top of the repository. There, dotnet does not find a local tool of another folder.
    [Theory]
    [InlineData("", "app", false, null, "betterernet merge %O %A %B")]
    [InlineData("", "tools", false, "tools/my $tests.cs", "dotnet 'tools/my $tests.cs' -- merge %O %A %B")]
    [InlineData("", "", true, null, "dotnet betterernet merge %O %A %B")]
    [InlineData("", "it's/50%Off", true, null, @"cd -- 'it'\''s/50%%Off' && dotnet betterernet merge '../../'%O '../../'%A '../../'%B")]
    [InlineData("my app", "", true, null, "cd -- '..' && dotnet betterernet merge 'my app/'%O 'my app/'%A 'my app/'%B")]
    public async Task Init_Automerge_RegistersWhatWasStarted(string repository, string directory, bool isLocalTool, string? script, string expected)
    {
        Git($"init --quiet \"{PathOf(repository)}\"");
        Directory.CreateDirectory(PathOf(directory));
        var commands = new BettererCommands([], _output, _error, PathOf(directory), script is null ? null : PathOf(script), isLocalTool);

        Assert.Equal(0, await commands.RunAsync(["init", "--automerge", "--results", Path.Combine(PathOf(repository), "tests.results")]));

        Assert.Equal(expected, Git($"-C \"{PathOf(repository)}\" config merge.betterer.driver"));
    }

    [Fact]
    public async Task AScript_AddsItsTestsToTheConfiguration_AndTheirPathsStartThere()
    {
        _script = PathOf("betterer.cs");
        Write("tools/betterer.json", Todos);
        Write("tools/A.cs", "// TODO");
        var files = new BettererTest("Files", context => [new("found") { File = Directory.GetFiles(context.BaseDirectory, "*.cs")[0] }]);

        Assert.Equal(1, await CallAsync("ci -c tools/betterer.json", files));
        Assert.Contains("is out of date for 2 test(s): TODOs, Files. Run `dotnet betterer.cs -- start --config tools/betterer.json` and commit", _output.ToString());

        Assert.Equal(0, await CallAsync("start -c tools/betterer.json", files));
        var recorded = BettererResultsFile.Read(PathOf("tools/.betterer.results"));
        Assert.Equal(["Files", "TODOs"], recorded.Keys);
        Assert.DoesNotContain("do not exist", _output.ToString());
        Assert.All(recorded.Values, result => Assert.Equal("A.cs", ((BettererIssues)result).All[0].File));

        Assert.Equal(0, await CallAsync("--help"));
        Assert.Contains("Usage: dotnet betterer.cs -- [command] [options]", _output.ToString());
    }

    [Fact]
    public async Task AScript_IsKnownByWhatTheSdkSays_AndNeedsNoConfiguration()
    {
        const string Key = "EntryPointFilePath"; // nothing else in these tests reads it
        AppContext.SetData(Key, PathOf("betterer.cs"));
        try
        {
            Assert.Equal(0, await BettererCli.RunAsync(["start", "--reporter", "silent"], Number("a", 1)));
            Assert.Equal(1, Recorded("a")?.Size);

            Assert.Equal(1, await BettererCli.RunAsync(["start", "--reporter", "silent"], Number("a", 2)));
            Assert.Equal(1, Environment.ExitCode); // for a script that forgets to return it
        }
        finally
        {
            AppContext.SetData(Key, null);
            Environment.ExitCode = 0;
        }
    }

    [Fact]
    public async Task Watch_RunsAgainAfterEveryChange_AndGoesOnAfterAnError()
    {
        Directory.CreateDirectory(PathOf("repo/.git")); // it watches the whole repository
        Directory.CreateDirectory(PathOf("repo/app"));
        Write("repo/src/a.txt", "TODO");
        await using var watch = new Watch(PathOf("repo/app"));
        await watch.WaitForAsync("There is no betterer.json");

        Write("repo/app/betterer.json", """{ "tests": { "TODOs": { "type": "regex", "pattern": "TODO", "includes": ["**/*.txt"], "directory": "../src" } } }""");
        await watch.WaitForAsync("[new] TODOs: 1");

        Write("repo/src/a.txt", "done");
        await watch.WaitForAsync("[better] TODOs: 1 -> 0");

        Write("new/b.txt", "TODO");
        Directory.Move(PathOf("new"), PathOf("repo/src/new")); // the only event is about the folder
        await watch.WaitForAsync("[worse] TODOs: 0 -> 1");

        File.Delete(PathOf("repo/src/new/b.txt"));
        await watch.WaitForAsync("[same] TODOs: 0");

        Write("repo/app/betterer.json", "{");
        await watch.WaitForAsync("is not valid.");

        Write("repo/app/A.cs", "// TODO");
        Write("repo/app/betterer.json", Todos);
        await watch.WaitForAsync("[worse] TODOs: 0 -> 1");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Watch_IgnoresWhatARunWrites(bool foldersExist)
    {
        Directory.CreateDirectory(PathOf(".git"));
        if (foldersExist)
        {
            Write("bin/A.dll");
            Write("obj/A.dll");
            Directory.CreateDirectory(PathOf("reports"));
        }

        var runs = 0;
        var build = new BettererTest("Build", _ =>
        {
            Write("bin/A.dll");
            Write("obj/A.dll");
            Write(".git/index");
            return ++runs;
        });
        await using var watch = new Watch(Root, "--update --sarif reports/out.sarif --markdown reports/out.md", build);
        await watch.WaitForAsync("Waiting for changes.");

        await Task.Delay(1000); // a change starts a run after 300 ms
        Assert.Equal(1, runs);

        Write(".editorconfig"); // only folders that start with a dot do not count
        Write(".globalconfig");
        await watch.WaitForAsync("Waiting for changes.");

        await Task.Delay(1000); // however much changes, one more run is enough
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task Watch_IgnoresTheResultsFile_AfterTheConfigurationNamedAnother()
    {
        Directory.CreateDirectory(PathOf("repo/.git"));
        Write("repo/betterer.json", "{}");
        var runs = 0;
        await using var watch = new Watch(PathOf("elsewhere"), "--update -c ../repo/betterer.json", new BettererTest("Runs", _ => ++runs));
        await watch.WaitForAsync("[new] Runs: 1");

        File.Move(Write("repo/.git/new", """{ "results": "other.results" }"""), PathOf("repo/betterer.json"), overwrite: true); // a single change
        await watch.WaitForAsync("[new] Runs: 2");

        await Task.Delay(1000);
        Assert.Equal(2, runs);
    }

    /// <summary>The command <c>watch</c>, which goes on until the end of the test. A test reads its output line by line.</summary>
    private sealed class Watch : StringWriter
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1); // normally, it takes a second

        private readonly CancellationTokenSource _stop = new(Timeout);
        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
        private readonly Task _command;

        public Watch(string directory, string options = "", params BettererTest[] tests) =>
            _command = new BettererCommands(tests, this, this, directory).RunAsync($"watch {options}".TrimEnd().Split(' '), _stop.Token);

        public override void WriteLine(string? value) => _lines.Writer.TryWrite(value!);

        public async Task WaitForAsync(string text)
        {
            while (!(await _lines.Reader.ReadAsync(_stop.Token)).Contains(text))
            {
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _command.WaitAsync(Timeout)); // it does not end by itself
            _stop.Dispose();
            await base.DisposeAsync();
        }
    }
}
