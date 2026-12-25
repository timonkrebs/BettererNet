using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRoslynTestTests : TestInDirectory
{
    [Fact]
    public async Task SyntaxQuery_FindsNodes_WithTheirPlace()
    {
        Write("src/Three.cs", "class A {} class B {}\r\n    class C {}");
        Write("src/obj/Generated.cs", "class D {}");

        var kinds = await FindAsync(BettererRoslynTest.SyntaxQuery("classes", ["**/*.cs"], node => node is ClassDeclarationSyntax));
        var names = await FindAsync(BettererRoslynTest.SyntaxQuery(
            "classes", ["*.cs"], node => node is ClassDeclarationSyntax, node => ((ClassDeclarationSyntax)node).Identifier.Text, directory: "src"));

        Assert.Equal(
            ["src/Three.cs:1:1 ClassDeclaration", "src/Three.cs:1:12 ClassDeclaration", "src/Three.cs:2:5 ClassDeclaration"],
            kinds.Select(issue => issue.ToString()));
        Assert.Equal(["A", "B", "C"], names.Select(issue => issue.Message));
    }

    [Fact]
    public async Task SyntaxQuery_SeesTheCodeThatTheOptionsSelect()
    {
        Write("A.cs", "#if DEBUG\nclass Debug {}\n#else\nclass Release {}\n#endif");

        Assert.Equal([4], await FindLinesAsync(null));
        Assert.Equal([2], await FindLinesAsync(new CSharpParseOptions(preprocessorSymbols: ["DEBUG"])));

        async Task<IEnumerable<int>> FindLinesAsync(CSharpParseOptions? options) =>
            (await FindAsync(BettererRoslynTest.SyntaxQuery("classes", ["**/*.cs"], node => node is ClassDeclarationSyntax, options: options)))
                .Select(issue => issue.Line);
    }

    [Fact]
    public async Task SyntaxQuery_WithoutAFile_Fails_InsteadOfLookingClean()
    {
        Write("bin/Generated.cs", "class A {}");

        var run = await RunAsync(BettererRoslynTest.SyntaxQuery("classes", ["**/*.cs"], node => node is ClassDeclarationSyntax));

        Assert.Equal(BettererRunStatus.Failed, run.Status);
        Assert.Contains("**/*.cs", run.Reason);
    }
}
