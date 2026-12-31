using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace BettererNet.Tests;

/// <summary>Starts the tool itself, for what only a process of its own has: an exit code, streams and an environment.</summary>
public sealed class ToolTests : TestInDirectory
{
    private static readonly string Tool = $"\"{Path.Combine(AppContext.BaseDirectory, "betterernet.dll")}\"";

    private async Task<(int ExitCode, string Output, string Error)> StartAsync(
        string program, string args, string directory = "", params (string Name, string Value)[] variables)
    {
        var startInfo = new ProcessStartInfo(program, args)
        {
            WorkingDirectory = PathOf(directory),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        startInfo.Environment.Remove("AGENT_TEMPDIRECTORY");
        startInfo.Environment.Remove("GITHUB_STEP_SUMMARY");
        foreach (var (name, value) in variables)
        {
            startInfo.Environment[name] = value;
        }

        using var process = Process.Start(startInfo)!;
        var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        return (process.ExitCode, (await output).TrimEnd(), (await error).TrimEnd());
    }

    private void WriteProject(string recorded = "")
    {
        Directory.CreateDirectory(PathOf(".git"));
        Write("tool/Größe.cs", "// TODO für später");
        Write("tool/.betterer.results", recorded);
        Write("tool/betterer.json", """{ "tests": { "Notizen": { "type": "regex", "pattern": "TODO.*" } } }""");
    }

    // Unless its runtime configuration allows it, a tool for .NET 10 does not start where only .NET 11 is installed.
    [Fact]
    public void MayRunOnANewerMajorVersionOfDotNet()
    {
        var config = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "betterernet.runtimeconfig.json")));

        Assert.Equal("Major", config?["runtimeOptions"]?["rollForward"]?.GetValue<string>());
    }

    // .NET needs this mode where there is no data about languages, as in small containers. It does not even know `en`.
    [Fact]
    public async Task BuildTest_WorksInTheInvariantMode()
    {
        Write("App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>
              </PropertyGroup>
            </Project>
            """);
        Write("App.cs", "class App;");
        Write("betterer.json", """{ "tests": { "Warnings": { "type": "build" } } }""");

        var (_, output, _) = await StartAsync(
            "dotnet",
            $"{Tool} start",
            variables: [("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "1"), ("UseSharedCompilation", "false")]);

        Assert.StartsWith("  [new] Warnings: 0", output);
    }

    [Theory]
    [InlineData("github", "::error title=Betterer (Notizen),file=tool/Größe.cs,line=1,col=4::TODO für später")]
    [InlineData("azure", "##vso[task.logissue type=error;sourcepath=tool/Größe.cs;linenumber=1;columnnumber=4;]Betterer (Notizen): TODO für später")]
    public async Task CiReporters_WriteUtf8(string reporter, string expected)
    {
        WriteProject(recorded: """{ "version": 2, "results": { "Notizen": {} } }""");

        var result = await StartAsync("dotnet", $"{Tool} ci --config tool/betterer.json --reporter {reporter}");

        Assert.Equal((1, expected, ""), (result.ExitCode, result.Output.Split('\n')[1].TrimEnd(), result.Error));
    }

    [Theory]
    [InlineData("github", "GITHUB_STEP_SUMMARY", "summary.md")]
    [InlineData("azure", "AGENT_TEMPDIRECTORY", "")]
    public async Task CiReporters_WriteTheSummaryWhereTheSystemLooksForIt(string reporter, string variable, string path)
    {
        WriteProject();

        await StartAsync("dotnet", $"{Tool} ci --config tool/betterer.json --reporter {reporter}", variables: [(variable, PathOf(path))]);

        Assert.StartsWith("## Betterer: FAILED", File.ReadAllText(Assert.Single(Directory.GetFiles(Root, "*.md"))));
    }

    [Theory]
    [InlineData("start -c tool/betterer.json", 0, "OK: 1 test(s), 1 new.", "")]
    [InlineData("ci -c tool/betterer.json", 1, "The results file is out of date for 1 test(s): Notizen. Run `dotnet betterernet start --config tool/betterer.json` and commit the updated results file.", "")]
    [InlineData("ci -c tool/betterer.json -R silent", 1, "", "")]
    [InlineData("--bogus", 2, "", "Unknown option '--bogus'. See --help.")]
    public async Task TheExitCode_TellsHowItWent(string args, int exitCode, string lastLine, string error)
    {
        WriteProject();

        var result = await StartAsync("dotnet", $"{Tool} {args}");

        Assert.Equal((exitCode, lastLine, error), (result.ExitCode, result.Output.Split('\n')[^1], result.Error));
    }

    // .NET keeps the mutex for the results file in the home directory. A container may not have one.
    [Fact]
    public async Task WithoutAHomeDirectory_ItStillRuns()
    {
        WriteProject();

        var result = await StartAsync("dotnet", $"{Tool} start -c tool/betterer.json", variables: [("HOME", $"{Write("file")}/home")]);

        Assert.Equal((0, "OK: 1 test(s), 1 new.", ""), (result.ExitCode, result.Output.Split('\n')[^1], result.Error));
    }

    // Git sets GIT_DIR for the hooks of a linked worktree, and then takes the current directory for the top of the worktree.
    [Theory]
    [InlineData("", "--config tool/betterer.json")]
    [InlineData("tool", "")]
    public async Task Precommit_InALinkedWorktree_AddsTheResultsUnderTheirPath(string directory, string options)
    {
        await StartAsync("git", "init --quiet");
        WriteProject();

        var result = await StartAsync("dotnet", $"{Tool} precommit {options}", directory, ("GIT_DIR", PathOf(".git")));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("tool/.betterer.results", (await StartAsync("git", "ls-files")).Output);
    }

    [Fact]
    public async Task Precommit_WithoutGit_Fails()
    {
        WriteProject();

        var result = await StartAsync("dotnet", $"{Tool} precommit --config tool/betterer.json", variables: [("PATH", Root)]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("'git'", result.Error);
    }
}
