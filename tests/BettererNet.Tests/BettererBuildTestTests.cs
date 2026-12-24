using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace BettererNet.Tests;

// These tests run real builds of small projects that need nothing but the SDK.
public sealed class BettererBuildTestTests : IDisposable
{
    private const string App = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Library</OutputType></PropertyGroup>
          <ItemGroup><Compile Include="../Shared.cs" /><ProjectReference Include="../Lib/Lib.csproj" /></ItemGroup>
        </Project>
        """;

    private const string Lib = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
          <ItemGroup><Compile Include="../Shared.cs" /></ItemGroup>
        </Project>
        """;

    private readonly string _temp = Directory.CreateTempSubdirectory("betterernet").FullName;
    private readonly string _dir;

    public BettererBuildTestTests()
    {
        // Neither the path, nor the settings of the machine, nor a report the projects write themselves may matter.
        _dir = Path.Combine(_temp, "Größe 100%, neu");
        Environment.SetEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "de");
        Environment.SetEnvironmentVariable("MSBUILDTERMINALLOGGER", "on");
        Write("Directory.Build.targets", "<Project><PropertyGroup><ErrorLog>own.sarif</ErrorLog></PropertyGroup></Project>");

        Write("All.slnx", """<Solution><Project Path="App/App.csproj" /><Project Path="Lib/Lib.csproj" /></Solution>""");
        Write("Shared.cs", "class Shared { void M() { int unused = 1; } }");
        Write("App/App.csproj", App);
        Write("App/App.cs", "class App { }");
        Write("Lib/Lib.csproj", Lib);
        Write("Lib/Lib.cs", "public class Lib\n{\n    public int Length(string? text) => text.Length;\n}\n");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", null);
        Environment.SetEnvironmentVariable("MSBUILDTERMINALLOGGER", null);
        Directory.Delete(_temp, recursive: true);
    }

    private void Write(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static Task<BettererRunSummary> Run(IBettererTest test, JsonNode? baseline = null, BettererRunContext? context = null) =>
        test.RunAsync(baseline, context ?? new BettererRunContext());

    private static IEnumerable<string> IssuesOf(BettererRunSummary summary) =>
        BettererFileIssuesSerializer.Instance.Deserialize(summary.Result).Files
            .SelectMany(file => file.Value.Select(issue => $"{file.Key}:{issue.Line}:{issue.Column} {issue.Message}"));

    [Fact]
    public async Task Build_TracksTheWarningsOfAllProjects_AndRatchets()
    {
        var test = BettererBuildTest.Create("Warnings", Path.Combine(_dir, "All.slnx"));
        const string nullable = "Lib/Lib.cs:3:40 CS8602: Dereference of a possibly null reference.";
        const string unused = "Shared.cs:1:31 CS0219: The variable 'unused' is assigned but its value is never used"; // in both projects

        var first = await Run(test);
        Assert.Equal(BettererRunStatus.New, first.Status);
        Assert.Equal([nullable, unused], IssuesOf(first));
        Assert.Equal(_dir, first.BaseDirectory);

        // The next build has nothing to compile, which must not look like nothing to report.
        var compiled = File.GetLastWriteTimeUtc(Path.Combine(_dir, "Lib/obj/Debug/net10.0/Lib.betterer.sarif"));
        var unchanged = await Run(test, first.Result);
        Assert.Equal(BettererRunStatus.Same, unchanged.Status);
        Assert.Equal([nullable, unused], IssuesOf(unchanged));
        Assert.Equal(compiled, File.GetLastWriteTimeUtc(Path.Combine(_dir, "Lib/obj/Debug/net10.0/Lib.betterer.sarif")));

        Write("Shared.cs", "class Shared { }");
        var fixedOne = await Run(test, unchanged.Result);
        Assert.Equal(BettererRunStatus.Better, fixedOne.Status);
        Assert.Equal([nullable], IssuesOf(fixedOne));

        Write("App/App.cs", "class App { void M() { int added = 1; } }");
        var added = await Run(test, fixedOne.Result);
        Assert.Equal(BettererRunStatus.Worse, added.Status);
        Assert.Contains("App/App.cs:1:28 CS0219: The variable 'added' is assigned but its value is never used", IssuesOf(added));
    }

    [Fact]
    public async Task TestsOfOneRun_ShareABuild_AndSelectRulesAtAnySeverity()
    {
        // CA1014 is about the project, not about a place in the code.
        Write(".globalconfig", """
            is_global = true
            dotnet_diagnostic.CS8602.severity = suggestion
            dotnet_diagnostic.CA1822.severity = suggestion
            dotnet_diagnostic.CA1014.severity = warning
            """);
        Write("Directory.Build.targets", """
            <Project>
              <Target Name="Count" AfterTargets="Build"><WriteLinesToFile File="builds.txt" Lines="1" /></Target>
            </Project>
            """);
        IBettererTest[] tests =
        [
            BettererBuildTest.Create("Warnings", Path.Combine(_dir, "Lib")),
            BettererBuildTest.Create("Nullable", Path.Combine(_dir, "Lib"), ["nullable"]),
            BettererBuildTest.Create("Others", Path.Combine(_dir, "Lib"), ["CA1822", "ca101*"]),
        ];

        var resultsFile = BettererResultsFile.Create(Path.Combine(_dir, BettererResultsFile.DefaultFileName));
        var context = new BettererRunContext();
        var suite = await BettererRunner.RunAsync(tests, resultsFile, context, maxDegreeOfParallelism: 3);

        Assert.Single(File.ReadAllLines(Path.Combine(_dir, "Lib", "builds.txt")));
        Assert.Equal(["../Shared.cs:1:31 CS0219", "Lib.csproj:1:1 CA1014"], RulesOf("Warnings"));
        Assert.Equal(["Lib.cs:3:40 CS8602"], RulesOf("Nullable"));
        Assert.Equal(["../Shared.cs:1:21 CA1822", "Lib.cs:3:16 CA1822", "Lib.csproj:1:1 CA1014"], RulesOf("Others"));

        // The next run looks at the code again, also with the same options.
        await BettererRunner.RunAsync(tests, resultsFile, context, maxDegreeOfParallelism: 3);
        Assert.Equal(2, File.ReadAllLines(Path.Combine(_dir, "Lib", "builds.txt")).Length);

        IEnumerable<string> RulesOf(string name) =>
            IssuesOf(suite.Runs.Single(run => run.Name == name)).Select(issue => issue[..issue.IndexOf(": ", StringComparison.Ordinal)]);
    }

    [Fact]
    public void Nullable_IsTheGroupOfTheCompiler()
    {
        var options = CSharpCommandLineParser.Default.Parse(["/warnaserror:nullable"], baseDirectory: null, sdkDirectory: null);

        Assert.Equal(options.CompilationOptions.SpecificDiagnosticOptions.Keys.Order(), BettererBuildTest.NullableWarnings.Order());
    }

    [Fact]
    public async Task Messages_FitEveryMachine_AndRevealMissingAnalyzers()
    {
        // Lib shows its internal types to App, where the file they share now defines the same type again.
        Write("Lib/Friends.cs", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")]");
        Write("packages/client/1.0.0/Client.cs", "class Client { Shared field; }");
        Write("packages/broken/1.0.0/Broken.dll", "not an analyzer");
        Write("Directory.Build.props", """
            <Project>
              <PropertyGroup><RestorePackagesPath>$(MSBuildThisFileDirectory)packages</RestorePackagesPath></PropertyGroup>
            </Project>
            """);
        Write("App/Directory.Build.targets", """
            <Project>
              <ItemGroup>
                <Compile Include="$(NuGetPackageRoot)/client/1.0.0/Client.cs" />
                <Analyzer Include="$(NuGetPackageRoot)/broken/1.0.0/Broken.dll" />
              </ItemGroup>
            </Project>
            """);

        // The results are stored next to the code, as with a configuration file in a directory of its own.
        var tools = Path.Combine(_dir, "tools");
        var summary = await Run(BettererBuildTest.Create("Build", Path.Combine(_dir, "App/"), ["CS0436"], baseDirectory: tools));

        // Without its analyzers, a project has fewer findings. That must not pass for progress.
        Assert.Equal(
            [
                "../App/App.csproj:1:1 CS8034: Unable to load Analyzer assembly ~/.nuget/packages/broken/1.0.0/Broken.dll : "
                    + "System.BadImageFormatException: PE image doesn't contain managed metadata.",
                "~/.nuget/packages/client/1.0.0/Client.cs:1:16 CS0436: The type 'Shared' in '../Shared.cs' conflicts with the imported "
                    + "type 'Shared' in 'Lib, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null'. Using the type defined in '../Shared.cs'.",
            ],
            IssuesOf(summary));
    }

    [Fact]
    public async Task WhatDoesNotBuild_Fails()
    {
        Write("Lib/Broken.cs", "class Broken { int number = \"text\"; }");
        var broken = await Run(BettererBuildTest.Create("Broken", Path.Combine(_dir, "All.slnx"), baseDirectory: _temp));
        Assert.Equal(BettererRunStatus.Failed, broken.Status);
        Assert.Contains("does not build", broken.Error!.Message);

        // The path is relative. On Windows, the console may not know the umlaut in it.
        Assert.Matches(
            @"\n +[^\s/\\]+ 100%, neu/Lib/Broken\.cs\(1,29\): error CS0029: Cannot implicitly convert type 'string' to 'int'$",
            broken.Error.Message);

        var missing = await Run(BettererBuildTest.Create("Missing", Path.Combine(_dir, "Missing.sln")));
        Assert.Equal(BettererRunStatus.Failed, missing.Status);
        Assert.Contains("does not exist", missing.Error!.Message);

        Write("Empty/Empty.slnx", "<Solution />");
        var empty = await Run(BettererBuildTest.Create("Empty", Path.Combine(_dir, "Empty")));
        Assert.Equal(BettererRunStatus.Failed, empty.Status);
        Assert.Contains("nothing to check", empty.Error!.Message);
    }
}
