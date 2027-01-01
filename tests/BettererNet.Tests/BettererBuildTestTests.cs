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

        // With a remote, SourceLink writes a file for the compiler after each commit, here some time after the report was requested.
        Write("Directory.Build.props", """
            <Project><Target Name="Wait" BeforeTargets="_GenerateSourceLinkFile"><Exec Command="dotnet --version" /></Target></Project>
            """);
        Write(".git/HEAD", "ref: refs/heads/main");
        Write(".git/refs/heads/main", new string('1', 40));
        Write(".git/config", "[remote \"origin\"]\n\turl = https://github.com/owner/name.git");

        var first = await RunAsync(test);
        Assert.Equal(BettererRunStatus.New, first.Status);
        Assert.Equal([basic, nullable, unused], ListIssues(first));

        // The next build has nothing to compile, which must not look like nothing to report.
        var assembly = new FileInfo(PathOf($"{Lib}/obj/Debug/net10.0/Lib.dll"));
        var compiled = assembly.LastWriteTimeUtc;
        var unchanged = await RunAsync(test);
        assembly.Refresh();
        Assert.Equal(BettererRunStatus.Same, unchanged.Status);
        Assert.Equal([basic, nullable, unused], ListIssues(unchanged));
        Assert.Equal(compiled, assembly.LastWriteTimeUtc);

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
            BettererBuildTest.Create("Nullable", $"{Lib}/", ["Nullable"]),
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

    // As in the documentation. Without this condition, the rule is off, and every warning is an error.
    [Fact]
    public async Task RuleThatIsOnlyOnForBettererNet_IsFound()
    {
        Write("Directory.Build.props", """
            <Project>
              <PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
              <PropertyGroup Condition="'$(BettererReports)' != ''">
                <AnalysisMode>All</AnalysisMode>
                <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
                <ArtifactsPath>$(MSBuildThisFileDirectory)obj/betterer</ArtifactsPath>
              </PropertyGroup>
            </Project>
            """);

        var issues = await FindAsync(BettererBuildTest.Create("Warnings", Lib));

        Assert.Contains("CA1062", issues.Select(issue => issue.Rule));
        Assert.False(Directory.Exists(PathOf($"{Lib}/obj"))); // or the next normal build would have nothing to compile, and show no errors
    }

    // MSBuild compares times to find out what to compile. That is not enough for a report.
    [Fact]
    public async Task Report_IsNeverOutdated()
    {
        var source = PathOf($"{Lib}/Lib.cs");
        var code = File.ReadAllText(source);
        var saved = File.GetLastWriteTimeUtc(source);
        string[] all = ["CS8602", "CS0219"], onlyNullable = ["CS8602"];
        Assert.Equal(all, await FindRulesAsync());

        // Nothing that is still there has changed when somebody deletes such a file, or leaves the branch that has it.
        var settings = Write($"{Lib}/.editorconfig", "[*.cs]\ndotnet_diagnostic.CS0219.severity = none");
        Assert.Equal(onlyNullable, await FindRulesAsync());
        File.Delete(settings);
        Assert.Equal(all, await FindRulesAsync());

        settings = Write("Directory.Build.props", "<Project><PropertyGroup><NoWarn>CS0219</NoWarn></PropertyGroup></Project>");
        File.SetLastWriteTimeUtc(settings, saved);
        Assert.Equal(onlyNullable, await FindRulesAsync());
        File.Delete(settings);
        Assert.Equal(all, await FindRulesAsync());

        // A compilation that fails says nothing about what was there before.
        Write($"{Lib}/Lib.cs", "error");
        await Assert.ThrowsAsync<InvalidOperationException>(FindRulesAsync);
        File.WriteAllText(source, code);
        File.SetLastWriteTimeUtc(source, saved);
        Assert.Equal(all, await FindRulesAsync());

        // Somebody stops the run before there is a report, and then builds the project without it.
        File.Move(PathOf($"{Lib}/obj/Debug/net10.0/Lib.betterer.sarif"), PathOf("moved.sarif"));
        Assert.Equal(all, await FindRulesAsync());

        // Somebody replaces a file and restores it later, with its old time.
        Write($"{Lib}/Shared.cs", "class Shared;");
        Assert.Equal(onlyNullable, await FindRulesAsync());
        File.SetLastWriteTimeUtc(Write($"{Lib}/Shared.cs", "class Shared { void M() { int unused = 1; } }"), saved);
        Assert.Equal(all, await FindRulesAsync());

        // Somebody saves a file while the compiler runs, but after MSBuild has read the file.
        Write($"{Lib}/Other.cs", "class Other;");
        Assert.Equal(all, await FindRulesAsync());
        settings = Write($"{Lib}/Lib.csproj", File.ReadAllText(PathOf($"{Lib}/Lib.csproj")).Replace("<Nullable>", "<NoWarn>CS0219</NoWarn><Nullable>"));
        File.SetLastWriteTimeUtc(settings, File.GetLastWriteTimeUtc(PathOf($"{Lib}/obj/Debug/net10.0/Lib.dll")).AddMilliseconds(-10));
        Assert.Equal(onlyNullable, await FindRulesAsync());

        // Somebody saves the project during a build: MSBuild has read the old file, but the list of inputs has the time of the new one.
        Write($"{Lib}/saved.xml", File.ReadAllText(settings).Replace("<NoWarn>CS0219</NoWarn>", ""));
        settings = Write($"{Lib}/Directory.Build.targets", """
            <Project><Target Name="Save" BeforeTargets="CoreCompile" Condition="Exists('saved.xml')"><Move SourceFiles="saved.xml" DestinationFiles="Lib.csproj" /></Target></Project>
            """);
        File.SetLastWriteTimeUtc(settings, saved); // the list only names the newest of the project files
        Assert.Equal(onlyNullable, await FindRulesAsync());
        Assert.Equal(all, await FindRulesAsync());

        // Another run sees newer files, and finishes while this one still compiles the older ones.
        Write($"{Lib}/Directory.Build.targets", """
            <Project><Target Name="Other" AfterTargets="BettererRequestReport"><WriteLinesToFile File="$(BettererLastReport).inputs" Lines="newer" Overwrite="true" /></Target></Project>
            """);
        await FindRulesAsync();
        Assert.DoesNotContain("newer", File.ReadAllText(PathOf($"{Lib}/obj/Debug/net10.0/Lib.betterer.sarif.inputs")));

        async Task<IEnumerable<string?>> FindRulesAsync() =>
            (await FindAsync(BettererBuildTest.Create("Warnings", Lib))).Select(issue => issue.Rule);
    }

    // Each build replaces the assembly of the other one, which App uses. So the second run must not read an old one.
    [Fact]
    public async Task ProjectThatIsBuiltTwiceWithDifferentSettings_HasTheWarningsOfBothBuilds()
    {
        Write("App/App.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
              <ItemGroup><ProjectReference Include="../{Lib}/Lib.csproj" AdditionalProperties="NoWarn=CS0219" /></ItemGroup>
              <Target Name="Again" AfterTargets="Build"><MSBuild Projects="../{Lib}/Lib.csproj" Properties="NoWarn=CS8632;Nullable=disable" /></Target>
            </Project>
            """);
        Write("App/App.cs", "class App { void M(Api api) => api.Take(null); }");
        Write($"{Lib}/Api.cs", "public class Api { public void Take(string text) { } }");
        var test = BettererBuildTest.Create("Warnings", "App");

        var issues = await FindAsync(test);

        Assert.Equal(["CS8625", "CS8602", "CS0219"], issues.Select(issue => issue.Rule));
        Assert.Equal(issues, await FindAsync(test));
    }

    [Fact]
    public async Task FileOfSeveralProjects_HasEachIssueOnce_AtTheWorseLevel()
    {
        Write($"{Lib}/Shared.cs", """
            #nullable enable
            class Shared
            {
                Shared? next = null;
                object? M(Shared? shared) => shared.next.next.next; // three warnings start at the same place
            }
            """);
        Write("App/.globalconfig", "is_global = true\ndotnet_diagnostic.CS8602.severity = suggestion\ndotnet_diagnostic.CA1014.severity = warning");
        Write("Wpf/Wpf_x1y2z3_wpftmp.csproj", File.ReadAllText(PathOf("App/App.csproj"))); // to compile XAML, WPF builds such a project
        Write("Wpf/Wpf.cs", "class Wpf { void M() { int unused = 1; } }");
        Write("None/None.csproj", """
            <Project>
              <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
              <Target Name="CoreCompile" /><Target Name="CopyFilesToOutputDirectory" /> <!-- as in the SDK Microsoft.Build.NoTargets -->
            </Project>
            """);
        Write("All.slnx", $"""
            <Solution>
              <Project Path="App/App.csproj" /><Project Path="Wpf/Wpf_x1y2z3_wpftmp.csproj" /><Project Path="None/None.csproj" /><Project Path="{Lib}/Lib.csproj" />
            </Solution>
            """);

        var runs = await BettererRunner.RunAsync(
            [BettererBuildTest.Create("Warnings", "All.slnx"), BettererBuildTest.Create("Nullable", "All.slnx", ["nullable"])],
            ResultsPath,
            new() { BaseDirectory = Root, AcceptsNew = true });

        const string message = "CS8602: Dereference of a possibly null reference.", chain = $"{Lib}/Shared.cs:5:34 {message}";
        string[] nullable = [$"{Lib}/Lib.cs:3:40 {message}", chain, chain, chain];
        Assert.Equal(["App/App.csproj CA1014: Mark assemblies with CLSCompliant", .. nullable], ListIssues(runs[0]));
        Assert.Equal(nullable, ListIssues(runs[1]));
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
    [InlineData(new[] { "8602" }, "'8602' is not a diagnostic ID.")]
    [InlineData(new[] { "nulable" }, "'nulable' is not a diagnostic ID.")]
    [InlineData(new string[0], "The list of diagnostics is empty.")]
    public void DiagnosticsThatMatchNothing_AreRejected(string[] diagnostics, string expected)
    {
        var error = Assert.Throws<ArgumentException>(() => BettererBuildTest.Create("Build", "All.slnx", diagnostics));

        Assert.Equal(expected, error.Message);
    }

    // No issues would pass for a perfect result, also if somebody switches a rule off later.
    [Fact]
    public async Task DiagnosticThatNobodyCanFind_FailsTheTest()
    {
        const string isOff = "is off in every project, so it finds nothing. Give it at least the severity 'suggestion'.";
        const string ide = "The IDE rules need <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>.";
        const string notNullable = "finds nothing, because no project has <Nullable>enable</Nullable>.";
        Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>
            """);
        Write("App/App.cs", "#nullable enable annotations\nclass App { string? Header => \"#pragma warning disable IDE1006\"; string[] Names => [\"MANIFEST\", \"MANAGEMENT_OF_THE_APPLICATION_NUMBER_1\", \"XY1\", \"XY1A2\"]; }");
        Write("App/.editorconfig", """
            [*.cs]
            dotnet_diagnostic.CA1822.severity = silent
            dotnet_diagnostic.CA2200.severity = none
            dotnet_diagnostic.CA1501.severity = suggestion
            dotnet_diagnostic.CA1505.severity = none
            """);
        await AssertReasonsAsync(new()
        {
            ["CA1822"] = $"'CA1822' {isOff}", // Header could be static, which only an editor would show.
            ["CA2200"] = $"'CA2200' {isOff}",

            // These two belong to the same analyzer as CA1501, which is on. The compiler describes them differently then.
            ["CA1502"] = $"'CA1502' {isOff}", // by default
            ["CA1505"] = $"'CA1505' {isOff}",
            ["CA170*"] = $"'CA170*' {isOff}",
            ["CA18O6 CA1822"] = $"No analyzer that runs knows 'CA18O6'. 'CA1822' {isOff}",
            ["SYSLIB001"] = "No analyzer that runs knows 'SYSLIB001'.", // It is a part of SYSLIB0011,
            ["SYSLIB103"] = "No analyzer that runs knows 'SYSLIB103'.", // and these two of SYSLIB1031.
            ["YSLIB103*"] = "No analyzer that runs knows 'YSLIB103*'.",
            ["MA*"] = "No analyzer that runs knows 'MA*'.", // App.cs contains texts that start like that,
            ["XY1*"] = "No analyzer that runs knows 'XY1*'.",
            ["IDE100*"] = $"No analyzer that runs knows 'IDE100*'. {ide}", // and one that mentions this ID.
            ["nullable"] = $"'nullable' {notNullable}",
            ["cs8602"] = $"'cs8602' {notNullable}",
            ["cs8632 CS8669"] = null, // They are about code that does not enable it.
        });

        Write("App/App.cs", "class App { string? text; }"); // CS8632
        Write("Directory.Build.props", "<Project><PropertyGroup><RunAnalyzersDuringBuild>false</RunAnalyzersDuringBuild></PropertyGroup></Project>");
        await AssertReasonsAsync(new() { ["nullable"] = null, ["CA1806"] = "No analyzer that runs knows 'CA1806'." });

        async Task AssertReasonsAsync(Dictionary<string, string?> reasons)
        {
            var tests = reasons.Keys.Select(ids => BettererBuildTest.Create(ids, "App", ["CS0219", .. ids.Split(' ')]));
            var runs = await BettererRunner.RunAsync([.. tests], ResultsPath, new() { BaseDirectory = Root, AcceptsNew = true });
            Assert.Equal(reasons.Values, runs.Select(run => run.Reason?["failed: ".Length..]));
        }
    }

    [Fact]
    public async Task DiagnosticThatFindsNothing_Passes_IfItCould()
    {
        Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>
            """);

        // No analyzer declares the IDs of obsolete APIs and of source generators.
        string[] withoutAnalyzer =
        [
            "CS0219", "AD0001", "SYSLIB5006", "syslib5*", "*B5006", "SYSLIB1031", "SYSLIB*1031", "APP001", "app0*", "APP001*", "OldApi",
            "old*", "GenFailed", "gen1*",
        ];
        Write("App/App.cs", """
            using System;
            class App
            {
                [Obsolete("Use N.", DiagnosticId = "APP001")] public void M() { }
                [Obsolete("Use N.", DiagnosticId = "OldApi")] public void L() { }
                public string[] N() => ["GenFailed", "GEN101"];
            }
            """);
        Write("App/New.cs", "  #nullable enable\nclass New { }");

        Write("App/.editorconfig", """
            [New.cs]
            dotnet_diagnostic.CA1806.severity = none
            dotnet_diagnostic.CA1501.severity = suggestion
            [*.cs]
            dotnet_diagnostic.CA1502.severity = suggestion
            """);
        Write($"{Lib}/.editorconfig", "[*.cs]\ndotnet_diagnostic.CA1505.severity = suggestion");
        Write($"{Lib}/Lib.cs", "public class Lib { }");
        Write($"{Lib}/Shared.cs", "class Shared { }");
        BettererTest[] tests =
        [
            BettererBuildTest.Create("On in one of the projects", "All.slnx", [.. withoutAnalyzer, "CA1501", "CA1505", "CA15*", "ca2200"]),
            BettererBuildTest.Create("On in one of the files", "App", ["CA1806", "CA1501", "CA1502", "nullable", "CS8602"]),
            BettererBuildTest.Create("On in the project", Lib, ["CA1505", "nullable", "CS8602"]),
        ];

        var runs = await BettererRunner.RunAsync(tests, ResultsPath, new() { BaseDirectory = Root, AcceptsNew = true });

        Assert.All(runs, run => Assert.Equal((null, 0), (run.Reason, run.Result?.Size)));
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
            [BettererBuildTest.Create("Build", "../App/", ["CS0436"]), BettererBuildTest.Create("Unknown rule", "../App/", ["S3776"])],
            ResultsPath,
            new() { BaseDirectory = PathOf("tools"), AcceptsNew = true });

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
        Assert.StartsWith("failed: No analyzer that runs knows 'S3776'. ", runs[1].Reason);
        Assert.Contains(" CS8034: Unable to load Analyzer assembly ~/.nuget/packages/broken/1.0.0/Broken.dll ", runs[1].Reason);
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
            Environment =
            {
                ["DOTNET_CLI_UI_LANGUAGE"] = "de",
                ["PreferredUILang"] = "de",
                ["MSBUILDTERMINALLOGGER"] = "on",
                ["DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION"] = "1",
                ["FORCE_COLOR"] = "1", // for SDK 11, if no process of another build is reused
                ["MSBUILDDISABLENODEREUSE"] = "1",
                ["TERM"] = "xterm",
            },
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
