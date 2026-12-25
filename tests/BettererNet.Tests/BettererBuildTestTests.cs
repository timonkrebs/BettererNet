using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace BettererNet.Tests;

// These tests run real builds of small projects that need nothing but the SDK.
public sealed class BettererBuildTestTests : TestInDirectory
{
    // The characters in a path must not matter.
    private const string Lib = "Größe 100%, neu";

    public BettererBuildTestTests()
    {
        // The projects ask for a report of their own.
        Write("Directory.Build.targets", "<Project><PropertyGroup><ErrorLog>own.sarif</ErrorLog></PropertyGroup></Project>");

        Write("All.slnx", $"""
            <Solution><Project Path="App/App.csproj" /><Project Path="Basic/Basic.vbproj" /><Project Path="{Lib}/Lib.csproj" /></Solution>
            """);
        Write("App/App.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup><Compile Include="../{Lib}/Shared.cs" /><ProjectReference Include="../{Lib}/Lib.csproj" /></ItemGroup>
            </Project>
            """);
        Write("App/App.cs", "class App { }");
        Write("Basic/Basic.vbproj", """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>
            """);
        Write("Basic/Basic.vb", "Class Basic\n  Sub M()\n    Dim unused As Integer\n  End Sub\nEnd Class\n");
        Write($"{Lib}/Lib.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
            </Project>
            """);
        Write($"{Lib}/Lib.cs", "public class Lib\n{\n    public int Length(string? text) => text.Length;\n}\n");
        Write($"{Lib}/Shared.cs", "class Shared { void M() { int unused = 1; } }");
    }

    private static IEnumerable<string> ListIssues(BettererRunSummary run) => ((BettererIssues)run.Result!).All.Select(issue => issue.ToString());

    [Fact]
    public async Task Build_TracksTheWarningsOfAllProjects_AndRatchets()
    {
        var test = BettererBuildTest.Create("Warnings", "All.slnx");
        const string basic = "Basic/Basic.vb:3:9 BC42024: Unused local variable: 'unused'.";
        const string nullable = $"{Lib}/Lib.cs:3:40 CS8602: Dereference of a possibly null reference.";
        const string unused = $"{Lib}/Shared.cs:1:31 CS0219: The variable 'unused' is assigned but its value is never used"; // in both projects

        var first = await RunAsync(test);
        Assert.Equal(BettererRunStatus.New, first.Status);
        Assert.Equal([basic, nullable, unused], ListIssues(first));

        // The next build has nothing to compile, which must not look like nothing to report.
        var report = new FileInfo(PathOf($"{Lib}/obj/Debug/net10.0/Lib.betterer.sarif"));
        var compiled = report.LastWriteTimeUtc;
        var unchanged = await RunAsync(test);
        report.Refresh();
        Assert.Equal(BettererRunStatus.Same, unchanged.Status);
        Assert.Equal([basic, nullable, unused], ListIssues(unchanged));
        Assert.Equal(compiled, report.LastWriteTimeUtc);

        Write($"{Lib}/Shared.cs", "class Shared { }");
        var better = await RunAsync(test);
        Assert.Equal(BettererRunStatus.Better, better.Status);
        Assert.Equal([basic, nullable], ListIssues(better));

        Write("App/App.cs", "class App { void M() { int added = 1; } }");
        var worse = await RunAsync(test);
        Assert.Equal(BettererRunStatus.Worse, worse.Status);
        Assert.Equal(["+ App/App.cs:1:28 CS0219: The variable 'added' is assigned but its value is never used"], worse.ListNewIssues());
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
              <Target Name="Count" AfterTargets="Build"><WriteLinesToFile File="builds.txt" Lines="$(Configuration)" /></Target>
            </Project>
            """);
        BettererTest[] tests =
        [
            BettererBuildTest.Create("Warnings", Lib),
            BettererBuildTest.Create("Nullable", $"{Lib}/", ["nullable"]),
            BettererBuildTest.Create("Others", PathOf(Lib), ["CA1822", "ca101*"]),
            BettererBuildTest.Create("Release", Lib, ["CS0219"], "Release"),
        ];
        var options = new BettererRunOptions { BaseDirectory = Root, AcceptsNew = true };

        var runs = await BettererRunner.RunAsync(tests, ResultsPath, options);

        Assert.Equal(["Debug", "Release"], File.ReadAllLines(PathOf($"{Lib}/builds.txt")));
        Assert.Equal(
            [
                $"Warnings {Lib}/Lib.csproj CA1014", $"Warnings {Lib}/Shared.cs:1:31 CS0219",
                $"Nullable {Lib}/Lib.cs:3:40 CS8602",
                $"Others {Lib}/Lib.cs:3:16 CA1822", $"Others {Lib}/Lib.csproj CA1014", $"Others {Lib}/Shared.cs:1:21 CA1822",
                $"Release {Lib}/Shared.cs:1:31 CS0219",
            ],
            runs.SelectMany(ListIssues, (run, issue) => $"{run.Test.Name} {issue.Split(": ")[0]}"));

        // The next run looks at the code again.
        await BettererRunner.RunAsync(tests[..3], ResultsPath, options);
        Assert.Equal(["Debug", "Release", "Debug"], File.ReadAllLines(PathOf($"{Lib}/builds.txt")));
    }

    [Fact]
    public void Nullable_IsTheGroupOfTheCompiler()
    {
        var options = CSharpCommandLineParser.Default.Parse(["/warnaserror:nullable"], baseDirectory: null, sdkDirectory: null);

        Assert.Equal(options.CompilationOptions.SpecificDiagnosticOptions.Keys.Order(), DiagnosticFilter.NullableWarnings.Order());
    }

    [Theory]
    [InlineData(new[] { "CA1822", "CS8602;CS8603" }, "'CS8602;CS8603' is not a diagnostic ID.")]
    [InlineData(new[] { "" }, "'' is not a diagnostic ID.")]
    [InlineData(new string[0], "The list of diagnostics is empty.")]
    public void DiagnosticsThatMatchNothing_AreRejected(string[] diagnostics, string expected)
    {
        var error = Assert.Throws<ArgumentException>(() => BettererBuildTest.Create("Build", "All.slnx", diagnostics));

        Assert.Equal(expected, error.Message);
    }

    [Fact]
    public async Task Messages_FitEveryMachine_AndRevealMissingAnalyzers()
    {
        // Lib shows its internal types to App, where the file they share now defines the same type again.
        Write($"{Lib}/Friends.cs", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")]");
        Write("packages/client/1.0.0/Client.cs", "class Client { Shared field; }");
        Write("packages/broken/1.0.0/Broken.dll", "not an analyzer");
        Write("Analyzer/Analyzer.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup><Reference Include="$(MSBuildToolsPath)/Roslyn/bincore/Microsoft.CodeAnalysis.dll" /></ItemGroup>
            </Project>
            """);
        Write("Analyzer/Crashing.cs", """
            using System.Collections.Immutable;
            using Microsoft.CodeAnalysis;
            using Microsoft.CodeAnalysis.Diagnostics;

            [DiagnosticAnalyzer(LanguageNames.CSharp)]
            public class Crashing : DiagnosticAnalyzer
            {
                public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
                    [new("TEST001", "Title", "Message", "Category", DiagnosticSeverity.Warning, true)];

                public override void Initialize(AnalysisContext context) => throw new System.InvalidOperationException("boom");
            }
            """);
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
                <ProjectReference Include="../Analyzer/Analyzer.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
              </ItemGroup>
            </Project>
            """);

        // The paths start in the directory of the configuration, which can be one of its own.
        var runs = await BettererRunner.RunAsync(
            [BettererBuildTest.Create("Build", "../App/", ["CS0436"])], ResultsPath, new() { BaseDirectory = PathOf("tools"), AcceptsNew = true });

        // Without its analyzers, a project has fewer findings. That must not pass for progress.
        Assert.Equal(
            [
                "../App/App.csproj AD0001: Analyzer 'Crashing' threw an exception of type 'System.InvalidOperationException' with message 'boom'.",
                "../App/App.csproj CS8034: Unable to load Analyzer assembly ~/.nuget/packages/broken/1.0.0/Broken.dll : "
                    + "System.BadImageFormatException: PE image doesn't contain managed metadata.",
                $"~/.nuget/packages/client/1.0.0/Client.cs:1:16 CS0436: The type 'Shared' in '../{Lib}/Shared.cs' conflicts with the imported "
                    + $"type 'Shared' in 'Lib, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null'. Using the type defined in '../{Lib}/Shared.cs'.",
            ],
            ListIssues(runs[0]));
    }

    [Fact]
    public async Task WhatDoesNotBuild_Fails_AndTheSettingsOfTheMachineDoNotMatter()
    {
        Write($"{Lib}/Broken.cs", "class Broken { int number = \"text\"; }");
        Write("Empty/Empty.slnx", "<Solution />");
        Write("betterer.json", """
            {
              "tests": {
                "Broken": { "type": "build", "project": "All.slnx" },
                "Missing": { "type": "build", "project": "Missing.sln" },
                "Empty": { "type": "build", "project": "Empty" }
              }
            }
            """);

        // Only another process can have other environment variables, because tests run in parallel.
        using var tool = Process.Start(new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "betterernet.dll"), "start"])
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            Environment = { ["DOTNET_CLI_UI_LANGUAGE"] = "de", ["MSBUILDTERMINALLOGGER"] = "on" },
        })!;
        var output = await tool.StandardOutput.ReadToEndAsync();
        await tool.WaitForExitAsync();

        Assert.Equal(1, tool.ExitCode);
        Assert.Contains($"failed: '{PathOf("All.slnx")}' does not build, so its warnings are unknown.", output);
        Assert.Contains($"failed: '{PathOf("Missing.sln")}' does not exist.", output);
        Assert.Contains($"failed: '{PathOf("Empty")}' contains no C# or Visual Basic project, so there is nothing to check.", output);

        // On Windows, the console may not know the umlaut in the path.
        Assert.Matches(
            @"\n +[^\s/\\]+ 100%, neu/Broken\.cs\(1,29\): error CS0029: Cannot implicitly convert type 'string' to 'int'\r?\n", output);
    }
}
