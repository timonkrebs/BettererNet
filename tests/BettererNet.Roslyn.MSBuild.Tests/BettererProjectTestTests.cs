using BettererNet;
using Microsoft.CodeAnalysis;
using Xunit;

namespace BettererNet.MSBuildTests;

public class BettererProjectTestTests
{
    // The sample project (restored as part of the solution build) is analysed via MSBuildWorkspace.
    private static string SampleProject =>
        Path.Combine(RepoRoot(), "samples", "SampleProject", "SampleProject.csproj");

    [Fact]
    public async Task FromProject_FindsNullableDiagnosticInRealProject()
    {
        // BadStuff.cs returns a possibly-null value from a non-nullable method (CS8603); finding it
        // requires the project's real nullable setting and references — i.e. the MSBuild workspace.
        var test = BettererProjectTest.FromProject("project", SampleProject, filter: d => d.Id == "CS8603");

        var summary = await test.RunAsync(null, new BettererRunContext());
        var issues = BettererFileIssuesSerializer.Instance.Deserialize(summary.Result);

        Assert.True(issues.TotalCount >= 1);
        Assert.Contains("BadStuff.cs", issues.Files.Keys);
        Assert.Equal(Path.GetDirectoryName(SampleProject), summary.BaseDirectory);
    }

    [Fact]
    public async Task NullablePreset_FindsNullableWarnings()
    {
        var test = BettererNullableTest.Create("nullable", SampleProject);

        var summary = await test.RunAsync(null, new BettererRunContext());
        var issues = BettererFileIssuesSerializer.Instance.Deserialize(summary.Result);

        Assert.True(issues.TotalCount >= 1);
    }

    [Theory]
    [InlineData("CS8603", DiagnosticSeverity.Warning, true)]
    [InlineData("CS8603", DiagnosticSeverity.Error, true)] // with TreatWarningsAsErrors
    [InlineData("CS8603", DiagnosticSeverity.Hidden, false)]
    [InlineData("CS9113", DiagnosticSeverity.Warning, false)] // unread parameter, although numbered higher
    [InlineData("CS0168", DiagnosticSeverity.Warning, false)]
    [InlineData("CA8603", DiagnosticSeverity.Warning, false)]
    public void IsNullableWarning_GoesByTheIdAlone_UnlessHidden(string id, DiagnosticSeverity severity, bool expected)
    {
        var warningLevel = severity == DiagnosticSeverity.Error ? 0 : 1;
        var diagnostic = Diagnostic.Create(id, "Compiler", "message", severity, DiagnosticSeverity.Warning, isEnabledByDefault: true, warningLevel);

        Assert.Equal(expected, BettererNullableTest.IsNullableWarning(diagnostic));
    }

    [Fact]
    public async Task UnrestoredProject_Fails_InsteadOfLookingBetter()
    {
        var directory = Directory.CreateTempSubdirectory("betterernet").FullName;
        try
        {
            // The nullable warning depends on a type from the package. Without the package it disappears.
            var project = Path.Combine(directory, "App.csproj");
            await File.WriteAllTextAsync(project, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>
                  <ItemGroup><PackageReference Include="Newtonsoft.Json" Version="13.0.3" /></ItemGroup>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(directory, "A.cs"), """
                class A { string Read(string json) => Newtonsoft.Json.JsonConvert.DeserializeObject<string>(json); }
                """);

            var summary = await BettererNullableTest.Create("nullable", project).RunAsync(null, new BettererRunContext());

            Assert.Equal(BettererRunStatus.Failed, summary.Status);
            Assert.Contains("dotnet restore", summary.Error!.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BettererNet.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not locate the repository root.");
    }
}
