using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRoslynTestTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("betterernet").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteSource(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<BettererFileIssues> Run(BettererTest<BettererFileIssues> test) =>
        BettererFileIssuesSerializer.Instance.Deserialize((await test.RunAsync(null, new BettererRunContext())).Result);

    [Fact]
    public async Task Diagnostics_FindsNullableWarnings()
    {
        var path = WriteSource("N.cs", "class C { string F() { string x = null; return x; } }");

        var test = BettererRoslynTest.Diagnostics(
            "nullable",
            new[] { path },
            filter: diagnostic => diagnostic.Id.StartsWith("CS8", StringComparison.Ordinal),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var issues = await Run(test);

        Assert.True(issues.TotalCount >= 1);
    }

    [Fact]
    public async Task Diagnostics_CleanCode_IsClean()
    {
        var path = WriteSource("Clean.cs", "class C { int F() { return 1; } }");

        var test = BettererRoslynTest.Diagnostics(
            "clean",
            new[] { path },
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var issues = await Run(test);

        Assert.Equal(0, issues.TotalCount);
    }

    [Fact]
    public async Task SyntaxQuery_CountsMatchingNodes()
    {
        var path = WriteSource("Three.cs", "class A {} class B {} class C {}");

        var test = BettererRoslynTest.SyntaxQuery(
            "classes",
            new[] { path },
            node => node is ClassDeclarationSyntax,
            describe: node => ((ClassDeclarationSyntax)node).Identifier.Text);

        var issues = await Run(test);

        Assert.Equal(3, issues.TotalCount);
    }

    [Fact]
    public async Task Analyzers_ReportDiagnostics()
    {
        var path = WriteSource("Two.cs", "class A {} class B {}");
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new ClassDeclarationAnalyzer());

        var issues = await Run(BettererRoslynTest.Analyzers("classes", new[] { path }, analyzers));

        Assert.Equal(2, issues.TotalCount);
    }

    [Fact]
    public async Task CrashingAnalyzer_FailsTheRun_InsteadOfLookingClean()
    {
        var path = WriteSource("Two.cs", "class A {} class B {}");
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new ClassDeclarationAnalyzer(), new ClassDeclarationAnalyzer(crashes: true));

        // The filter only lets the analyzer's own findings through, so it hides the diagnostic about the crash.
        var summary = await BettererRoslynTest.Analyzers("classes", new[] { path }, analyzers, filter: d => d.Id == "TEST001")
            .RunAsync(null, new BettererRunContext());

        Assert.Equal(BettererRunStatus.Failed, summary.Status);
        Assert.Contains("boom", summary.Error!.Message);
    }

    [Fact]
    public async Task DiagnosticWithoutALocation_IsReported()
    {
        var path = WriteSource("A.cs", "class A {}");

        var issues = await Run(BettererRoslynTest.Diagnostics(
            "program",
            new[] { path },
            filter: diagnostic => diagnostic.Id == "CS5001", // no Main method
            compilationOptions: new CSharpCompilationOptions(OutputKind.ConsoleApplication)));

        Assert.Contains("CS5001", Assert.Single(issues.Files["(compilation)"]).Message);
    }

    [Fact]
    public async Task Paths_AreRelativeToTheBaseDirectory()
    {
        var path = WriteSource("A.cs", "class A { int x = null; }");

        BettererTest<BettererFileIssues>[] tests =
        [
            BettererRoslynTest.Diagnostics("errors", new[] { path }, baseDirectory: _dir),
            BettererRoslynTest.SyntaxQuery("classes", new[] { path }, node => node is ClassDeclarationSyntax, baseDirectory: _dir),
        ];
        foreach (var test in tests)
        {
            var summary = await test.RunAsync(null, new BettererRunContext());
            Assert.Equal(["A.cs"], BettererFileIssuesSerializer.Instance.Deserialize(summary.Result).Files.Keys);
            Assert.Equal(_dir, summary.BaseDirectory);
        }

        var byDefault = await Run(BettererRoslynTest.SyntaxQuery("classes", new[] { path }, node => node is ClassDeclarationSyntax));

        // The default is the current directory. On Windows that can be another drive, where a path stays absolute.
        Assert.Equal(Path.GetRelativePath(Directory.GetCurrentDirectory(), path).Replace('\\', '/'), Assert.Single(byDefault.Files.Keys));
    }
}

/// <summary>A trivial analyzer that flags every class declaration, used to exercise the analyzer path.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ClassDeclarationAnalyzer(bool crashes = false) : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "TEST001",
        "Class declaration",
        "Class '{0}'",
        "Test",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(
            analysis =>
            {
                if (crashes)
                {
                    throw new InvalidOperationException("boom");
                }

                var declaration = (ClassDeclarationSyntax)analysis.Node;
                analysis.ReportDiagnostic(Diagnostic.Create(Rule, declaration.Identifier.GetLocation(), declaration.Identifier.Text));
            },
            SyntaxKind.ClassDeclaration);
    }
}
