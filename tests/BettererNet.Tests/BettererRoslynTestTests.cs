using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRoslynTestTests : TestInDirectory
{
    [Fact]
    public async Task FindsNodes_WithTheirPlace()
    {
        Write("src/Three.cs", "class A {} class B {}\r\n    class C {}");
        Write("src/obj/Generated.cs", "class D {}");
        Write("src/old/Four.cs", "class E {}");

        var kinds = await FindAsync(BettererRoslynTest.Create("classes", ["**/*.cs"], node => node is ClassDeclarationSyntax, excludes: ["src/old/**"]));
        var names = await FindAsync(BettererRoslynTest.Create(
            "classes", ["*.cs"], node => node is ClassDeclarationSyntax, node => ((ClassDeclarationSyntax)node).Identifier.Text, directory: "src/obj"));

        Assert.Equal(
            ["src/Three.cs:1:1 ClassDeclaration", "src/Three.cs:1:12 ClassDeclaration", "src/Three.cs:2:5 ClassDeclaration"],
            kinds.Select(issue => issue.ToString()));
        Assert.Equal(["D"], names.Select(issue => issue.Message));
    }

    [Fact]
    public async Task SeesTheCodeThatTheOptionsSelect()
    {
        Write("A.cs", "#if DEBUG\nclass Debug {}\n#else\nclass Release {}\n#endif");

        Assert.Equal([4], await FindLinesAsync(null));
        Assert.Equal([2], await FindLinesAsync(new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])));

        async Task<IEnumerable<int>> FindLinesAsync(CSharpParseOptions? options) =>
            (await FindAsync(BettererRoslynTest.Create("classes", ["**/*.cs"], node => node is ClassDeclarationSyntax, options: options)))
                .Select(issue => issue.Line);
    }

    // An older parser takes the first one for a class that is not public, and the last one for a method.
    [Fact]
    public async Task UnderstandsCSharp15()
    {
        Write("Shape.cs", "public closed class Shape;\npublic class Circle : Shape;\npublic union Either(int, string);\n");

        var issues = await FindAsync(BettererRoslynTest.Create(
            "public types",
            ["*.cs"],
            node => node is TypeDeclarationSyntax type && type.Modifiers.Any(SyntaxKind.PublicKeyword),
            node => ((TypeDeclarationSyntax)node).Identifier.Text));

        Assert.Equal(["Shape", "Circle", "Either"], issues.Select(issue => issue.Message));
    }

    // A file without a statement is a node itself. Directives and documentation are nodes, too.
    [Fact]
    public async Task SeesEveryNode()
    {
        Write("A.cs", "#pragma warning disable CS0168\n/// <summary>A</summary>\nclass A;\n");
        var expected = new[] { SyntaxKind.CompilationUnit, SyntaxKind.PragmaWarningDirectiveTrivia, SyntaxKind.XmlElement, SyntaxKind.ClassDeclaration };

        var issues = await FindAsync(BettererRoslynTest.Create("nodes", ["*.cs"], node => expected.Contains(node.Kind())));

        Assert.Equal(expected.Select(kind => kind.ToString()).Order(), issues.Select(issue => issue.Message).Order());
    }

    [Fact]
    public async Task GivesTheSameTexts_WhateverTheLineEndingsAre()
    {
        var test = BettererRoslynTest.Create("classes", ["*.cs"], node => node is ClassDeclarationSyntax, node => node.ToString());

        Write("A.cs", "class A\n{\n}\n");
        await RunAsync(test);
        Write("A.cs", "class A\r\n{\r\n}\r\n");

        Assert.Equal(BettererRunStatus.Same, (await RunAsync(test)).Status);
    }

    [Fact]
    public async Task WithoutAFile_Fails_InsteadOfLookingClean()
    {
        Write("bin/Generated.cs", "class A {}");

        var run = await RunAsync(BettererRoslynTest.Create("classes", ["**/*.cs"], node => node is ClassDeclarationSyntax));

        Assert.Equal(BettererRunStatus.Failed, run.Status);
        Assert.Contains("**/*.cs", run.Reason);
    }
}
