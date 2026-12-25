using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BettererNet;

/// <summary>
/// Finds C# code by its syntax, where a regular expression is too coarse. For what the compiler and the analyzers of a
/// project report, use <see cref="BettererBuildTest"/>.
/// </summary>
public static class BettererRoslynTest
{
    /// <summary>Create a test in which every syntax node with some property is an issue.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="includes">Globs of the files to search, such as <c>**/*.cs</c>.</param>
    /// <param name="predicate">Whether a node is an issue.</param>
    /// <param name="describe">The message of the issue. Defaults to the kind of the node, such as <c>MethodDeclaration</c>.</param>
    /// <param name="excludes">Globs of the files to leave out. Defaults to everything in <c>bin</c> and <c>obj</c>.</param>
    /// <param name="directory">
    /// The directory to search, in which the globs start. Defaults to <see cref="BettererRunContext.BaseDirectory"/>.
    /// </param>
    /// <param name="options">How to parse the files, for example with which preprocessor symbols.</param>
    public static BettererTest SyntaxQuery(
        string name,
        IEnumerable<string> includes,
        Func<SyntaxNode, bool> predicate,
        Func<SyntaxNode, string>? describe = null,
        IEnumerable<string>? excludes = null,
        string? directory = null,
        CSharpParseOptions? options = null) =>
        new(name, context =>
            from file in context.FindFiles(includes, excludes, directory)
            let text = File.ReadAllText(file).Replace("\r\n", "\n") // a message can contain several lines
            from node in CSharpSyntaxTree.ParseText(text, options).GetRoot().DescendantNodesAndSelf(descendIntoTrivia: true)
            where predicate(node)
            let position = node.GetLocation().GetLineSpan().StartLinePosition
            select new BettererIssue(describe?.Invoke(node) ?? node.Kind().ToString())
            {
                File = file,
                Line = position.Line + 1,
                Column = position.Character + 1,
            });
}
