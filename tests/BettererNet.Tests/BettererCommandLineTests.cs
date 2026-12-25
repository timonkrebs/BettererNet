using Xunit;

namespace BettererNet.Tests;

public sealed class BettererCommandLineTests
{
    private static BettererCommandLine Parse(string args) => BettererCommandLine.Parse(args.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static async Task<string> GetHelpAsync(string args)
    {
        var output = new StringWriter();
        Assert.Equal(0, await new BettererCommands([], output, output, currentDirectory: string.Empty).RunAsync(args.Split(' ')));
        return output.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    [Theory]
    [InlineData("start --config x.json --results x.results --filter a=1 --filter !b --update --reporter github --sarif x.sarif --markdown x.md")]
    [InlineData("start -c x.json -r x.results -f a=1 -f !b -u -R github --sarif x.sarif --markdown x.md")]
    [InlineData("--config=y.json --config=x.json --results=x.results --filter=a=1 --filter=!b --update --reporter=github --sarif=x.sarif --markdown=x.md start")]
    public void Options_CanBeWrittenInSeveralWays(string args)
    {
        var line = Parse(args);

        Assert.Equal("start", line.Command);
        Assert.Equal("x.json", line.Config);
        Assert.Equal("x.results", line.Results);
        Assert.Equal(["a=1", "!b"], line.Filters);
        Assert.True(line.Update);
        Assert.Equal("github", line.Reporter);
        Assert.Equal("x.sarif", line.Sarif);
        Assert.Equal("x.md", line.Markdown);
    }

    [Fact]
    public void WithoutArguments_TheTestsStart_AndTheConsoleReports()
    {
        var line = Parse("");

        Assert.Equal(("start", "console", false), (line.Command, line.Reporter, line.Update));
        Assert.Equal((null, null, null, null), (line.Config, line.Results, line.Sarif, line.Markdown));
        Assert.Empty(line.Filters);
    }

    [Theory]
    [InlineData("console", "console")]
    [InlineData("github", "github")]
    [InlineData("azure", "azure")]
    [InlineData("silent", "silent")]
    [InlineData("GitHub", "github")]
    public void Reporters_AreKnown_WhateverTheirCase(string name, string expected) =>
        Assert.Equal(expected, Parse($"ci --reporter {name}").Reporter);

    [Theory]
    [InlineData("--bogus", "Unknown option '--bogus'. See --help.")]
    [InlineData("start --workers 4", "Unknown option '--workers'. See --help.")]
    [InlineData("ci --config", "Missing value for --config.")]
    [InlineData("-f", "Missing value for --filter.")]
    [InlineData("--sarif= start", "Missing value for --sarif.")] // such as --sarif=$REPORT with an unset variable
    [InlineData("--update=yes", "--update takes no value.")]
    [InlineData("ci --update", "The command ci has no option --update.")]
    [InlineData("--sarif x.sarif results", "The command results has no option --sarif.")]
    [InlineData("merge ours theirs -r x.results", "The command merge has no option --results.")]
    [InlineData("stat", "Unknown command 'stat'. Expected: start, ci, precommit, watch, results, merge, init.")]
    [InlineData("ci start", "Unexpected argument 'start'.")]
    [InlineData("--reporter teamcity", "Unknown reporter 'teamcity'. Expected: console, github, azure, silent.")]
    [InlineData("merge ours", "Usage: merge [<base>] <ours> <theirs>")]
    [InlineData("merge base ours theirs more", "Usage: merge [<base>] <ours> <theirs>")]
    public void Mistakes_AreExplained(string args, string expected) =>
        Assert.Equal(expected, Assert.Throws<ArgumentException>(() => Parse(args)).Message);

    [Theory]
    [InlineData("results --help")]
    [InlineData("-h results")]
    [InlineData("results --filter ci --help")] // here, ci is no command
    public async Task Help_OfACommand_ExplainsWhatItAccepts(string args) => Assert.Equal(
        """
        Usage: betterernet results [options]

        Show what is recorded, without running a test.

        Options:
          -c, --config <path>       The betterer.json. By default, the one in the current directory, or next to the script.
          -r, --results <path>      The results file. By default, the one that the betterer.json names, or .betterer.results next to it.
          -f, --filter <regex>      Only take tests whose name matches, or does not match with a leading !. Repeatable.
          -h, --help                Show this help.
              --version             Show the version.
        """,
        await GetHelpAsync(args),
        ignoreLineEndingDifferences: true);

    [Fact]
    public void EmptyValue_IsMissing() =>
        Assert.Equal("Missing value for --sarif.", Assert.Throws<ArgumentException>(() => BettererCommandLine.Parse(["ci", "--sarif", ""])).Message);

    [Fact]
    public async Task Version_IsThatOfThePackage() =>
        Assert.Matches($@"^{typeof(BettererCli).Assembly.GetName().Version!.ToString(3)}(-[\w.-]+)?$", await GetHelpAsync("--version"));

    [Fact]
    public async Task Help_NeedsNoFilesToMerge() =>
        Assert.StartsWith("Usage: betterernet merge [options]\n\nMerge two versions", await GetHelpAsync("merge --help"));

    [Fact]
    public async Task Help_WithoutACommand_ListsAllCommandsAndOptions()
    {
        var help = await GetHelpAsync("--help");

        Assert.StartsWith("Usage: betterernet [command] [options]\n\nCommands:\n  start  ", help);
        Assert.All(
            ["ci", "precommit", "watch", "results", "merge", "init", "-c, --config <path>", "-u, --update", "    --strict", "    --automerge"],
            name => Assert.Contains($"\n  {name}  ", help));
    }
}
