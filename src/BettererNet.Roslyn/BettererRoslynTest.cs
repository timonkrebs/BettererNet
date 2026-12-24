using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace BettererNet;

/// <summary>
/// Factories for Roslyn-based file tests over C# source: compiler diagnostics (the analog of
/// betterer's <c>typescript</c> test, e.g. adopting nullable reference types incrementally),
/// analyzer diagnostics (the <c>eslint</c> analog), and syntax queries (the <c>tsquery</c> analog).
/// </summary>
/// <remarks>
/// Absolute source paths are stored relative to the <c>baseDirectory</c> of a test (by default the current
/// directory), so that the committed results file fits every machine.
/// </remarks>
public static class BettererRoslynTest
{
    // Diagnostics about the compilation as a whole, e.g. a missing entry point, are filed under this name.
    private const string NoFile = "(compilation)";

    private static readonly Lazy<IReadOnlyList<MetadataReference>> DefaultReferences = new(() =>
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    /// <summary>Track C# compiler diagnostics. Defaults to warnings and errors.</summary>
    public static BettererTest<BettererFileIssues> Diagnostics(
        string name,
        IReadOnlyList<string> sourcePaths,
        Func<Diagnostic, bool>? filter = null,
        CSharpCompilationOptions? compilationOptions = null,
        CSharpParseOptions? parseOptions = null,
        IEnumerable<MetadataReference>? references = null,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        string? baseDirectory = null)
    {
        var matches = filter ?? (diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning);
        return BettererFileTest.Create(name, async cancellationToken =>
        {
            var compilation = await CompileAsync(name, sourcePaths, compilationOptions, parseOptions, references, baseDirectory, cancellationToken)
                .ConfigureAwait(false);
            return ToIssues(compilation.GetDiagnostics(cancellationToken).Where(matches), baseDirectory);
        }, goal, deadline, fingerprint: () => BettererFileFingerprint.Compute(sourcePaths));
    }

    /// <summary>Track diagnostics reported by the given Roslyn analyzers.</summary>
    public static BettererTest<BettererFileIssues> Analyzers(
        string name,
        IReadOnlyList<string> sourcePaths,
        ImmutableArray<DiagnosticAnalyzer> analyzers,
        Func<Diagnostic, bool>? filter = null,
        CSharpCompilationOptions? compilationOptions = null,
        CSharpParseOptions? parseOptions = null,
        IEnumerable<MetadataReference>? references = null,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        string? baseDirectory = null)
    {
        var matches = filter ?? (_ => true);
        return BettererFileTest.Create(name, async cancellationToken =>
        {
            var compilation = await CompileAsync(name, sourcePaths, compilationOptions, parseOptions, references, baseDirectory, cancellationToken)
                .ConfigureAwait(false);
            var withAnalyzers = compilation.WithAnalyzers(analyzers, options: null);
            var diagnostics = await withAnalyzers.GetAnalyzerDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
            if (diagnostics.FirstOrDefault(diagnostic => diagnostic.Id is "AD0001" or "AD0002") is { } crash)
            {
                // Roslyn turns an exception in an analyzer or its driver into such a diagnostic and goes on
                // without the findings.
                throw new InvalidOperationException(crash.GetMessage(CultureInfo.InvariantCulture));
            }

            return ToIssues(diagnostics.Where(matches), baseDirectory);
        }, goal, deadline, fingerprint: () => BettererFileFingerprint.Compute(sourcePaths));
    }

    /// <summary>Count syntax nodes matching <paramref name="predicate"/> — the .NET answer to tsquery.</summary>
    public static BettererTest<BettererFileIssues> SyntaxQuery(
        string name,
        IReadOnlyList<string> sourcePaths,
        Func<SyntaxNode, bool> predicate,
        Func<SyntaxNode, string>? describe = null,
        CSharpParseOptions? parseOptions = null,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        string? baseDirectory = null)
    {
        var description = describe ?? (node => node.Kind().ToString());
        return BettererFileTest.Create(name, async cancellationToken =>
        {
            var issues = new BettererFileIssues { BaseDirectory = baseDirectory };
            foreach (var path in sourcePaths)
            {
                var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
                var file = Normalize(path, baseDirectory);
                var tree = CSharpSyntaxTree.ParseText(text, parseOptions, path: file, cancellationToken: cancellationToken);
                var root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);

                foreach (var node in root.DescendantNodes().Where(predicate))
                {
                    var span = node.GetLocation().GetLineSpan();
                    issues.Add(
                        file,
                        span.StartLinePosition.Line + 1,
                        span.StartLinePosition.Character + 1,
                        node.Span.Length,
                        description(node));
                }
            }

            return issues;
        }, goal, deadline, fingerprint: () => BettererFileFingerprint.Compute(sourcePaths));
    }

    private static async Task<CSharpCompilation> CompileAsync(
        string assemblyName,
        IReadOnlyList<string> sourcePaths,
        CSharpCompilationOptions? compilationOptions,
        CSharpParseOptions? parseOptions,
        IEnumerable<MetadataReference>? references,
        string? baseDirectory,
        CancellationToken cancellationToken)
    {
        var trees = new List<SyntaxTree>(sourcePaths.Count);
        foreach (var path in sourcePaths)
        {
            var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            trees.Add(CSharpSyntaxTree.ParseText(text, parseOptions, path: Normalize(path, baseDirectory), cancellationToken: cancellationToken));
        }

        return CSharpCompilation.Create(
            assemblyName,
            trees,
            references ?? DefaultReferences.Value,
            compilationOptions ?? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static BettererFileIssues ToIssues(IEnumerable<Diagnostic> diagnostics, string? baseDirectory)
    {
        var issues = new BettererFileIssues { BaseDirectory = baseDirectory };
        foreach (var diagnostic in diagnostics)
        {
            var span = diagnostic.Location.GetLineSpan();
            issues.Add(
                string.IsNullOrEmpty(span.Path) ? NoFile : Normalize(span.Path, baseDirectory),
                span.StartLinePosition.Line + 1,
                span.StartLinePosition.Character + 1,
                diagnostic.Location.SourceSpan.Length,
                $"{diagnostic.Id}: {diagnostic.GetMessage(CultureInfo.InvariantCulture)}");
        }

        return issues;
    }

    private static string Normalize(string path, string? baseDirectory) =>
        (Path.IsPathRooted(path) ? Path.GetRelativePath(baseDirectory ?? Directory.GetCurrentDirectory(), path) : path).Replace('\\', '/');
}
