using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace BettererNet;

/// <summary>
/// File tests that analyse a real project or solution via <c>MSBuildWorkspace</c>, so diagnostics use
/// the project's actual references, build options, and full source set (unlike the source-path-based
/// <c>BettererRoslynTest</c>). Requires the .NET SDK at runtime: Roslyn loads the project in a separate
/// build-host process, and that process locates the SDK's MSBuild itself. Restore the project first
/// (<c>dotnet restore</c>); the run fails if its packages are missing.
/// </summary>
public static class BettererProjectTest
{
    /// <summary>Track compiler diagnostics for a single <c>.csproj</c>. Defaults to warnings and errors.</summary>
    public static BettererTest<BettererFileIssues> FromProject(
        string name,
        string projectPath,
        Func<Diagnostic, bool>? filter = null,
        string? baseDirectory = null,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null)
    {
        var matches = filter ?? (diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning);
        var baseDir = baseDirectory ?? Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        return BettererFileTest.Create(
            name,
            ct => AnalyzeProjectAsync(projectPath, matches, baseDir, ct),
            goal,
            deadline,
            fingerprint: () => BettererFileFingerprint.Compute(EnumerateInputs(projectPath)));
    }

    /// <summary>
    /// Track compiler diagnostics across every C# project in a <c>.sln</c>. What a multi-targeted project
    /// reports for several frameworks counts once.
    /// </summary>
    public static BettererTest<BettererFileIssues> FromSolution(
        string name,
        string solutionPath,
        Func<Diagnostic, bool>? filter = null,
        string? baseDirectory = null,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null)
    {
        var matches = filter ?? (diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning);
        var baseDir = baseDirectory ?? Path.GetDirectoryName(Path.GetFullPath(solutionPath))!;
        return BettererFileTest.Create(
            name,
            ct => AnalyzeSolutionAsync(solutionPath, matches, baseDir, ct),
            goal,
            deadline,
            fingerprint: () => BettererFileFingerprint.Compute(EnumerateInputs(solutionPath)));
    }

    private static async Task<BettererFileIssues> AnalyzeProjectAsync(string projectPath, Func<Diagnostic, bool> matches, string baseDir, CancellationToken ct)
    {
        using var workspace = MSBuildWorkspace.Create();
        var project = await workspace.OpenProjectAsync(projectPath, cancellationToken: ct).ConfigureAwait(false);
        return await AnalyzeAsync(workspace, [project], matches, baseDir, ct).ConfigureAwait(false);
    }

    private static async Task<BettererFileIssues> AnalyzeSolutionAsync(string solutionPath, Func<Diagnostic, bool> matches, string baseDir, CancellationToken ct)
    {
        using var workspace = MSBuildWorkspace.Create();
        var solution = await workspace.OpenSolutionAsync(solutionPath, cancellationToken: ct).ConfigureAwait(false);
        return await AnalyzeAsync(workspace, solution.Projects, matches, baseDir, ct).ConfigureAwait(false);
    }

    private static async Task<BettererFileIssues> AnalyzeAsync(MSBuildWorkspace workspace, IEnumerable<Project> projects, Func<Diagnostic, bool> matches, string baseDir, CancellationToken ct)
    {
        ThrowIfProjectMissing(workspace);

        var issues = new BettererFileIssues { BaseDirectory = baseDir };
        var seen = new HashSet<(string? Project, string File, int Line, int Column, int Length, string Message)>();
        foreach (var project in projects)
        {
            var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
            if (compilation is null)
            {
                continue;
            }

            var diagnostics = compilation.GetDiagnostics(ct);
            ThrowIfNotRestored(workspace, project, diagnostics);

            foreach (var diagnostic in diagnostics.Where(matches))
            {
                // A diagnostic about the compilation as a whole has no file, so file it under the project.
                var span = diagnostic.Location.GetLineSpan();
                var file = Relativize(string.IsNullOrEmpty(span.Path) ? project.FilePath! : span.Path, baseDir);
                var (line, column) = (span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1);
                var length = diagnostic.Location.SourceSpan.Length;
                var message = $"{diagnostic.Id}: {diagnostic.GetMessage(CultureInfo.InvariantCulture)}";

                // The workspace opens a multi-targeted project once per framework; count a repeated finding once.
                if (seen.Add((project.FilePath, file, line, column, length, message)))
                {
                    issues.Add(file, line, column, length, message);
                }
            }
        }

        return issues;
    }

    // The workspace loads what it can and only records what went wrong, so a project that is missing or
    // incomplete would pass for an improvement. The records alone are no guide: NuGet audit warnings and F#
    // projects in the solution are "failures" too, while missing packages are not mentioned at all. So the
    // following checks look at the C# projects themselves.
    private static void ThrowIfProjectMissing(MSBuildWorkspace workspace)
    {
        var loaded = workspace.CurrentSolution.Projects.Select(project => project.FilePath!).ToList();
        var missing = workspace.Diagnostics.FirstOrDefault(problem =>
            problem.Kind == WorkspaceDiagnosticKind.Failure
            && problem.Message.Contains(".csproj", StringComparison.OrdinalIgnoreCase)
            && !loaded.Any(path => problem.Message.Contains(path, StringComparison.OrdinalIgnoreCase)));

        if (missing is not null)
        {
            throw new InvalidOperationException(missing.Message);
        }
    }

    private static void ThrowIfNotRestored(MSBuildWorkspace workspace, Project project, IEnumerable<Diagnostic> diagnostics)
    {
        // Genuine errors only, not warnings that the project treats as errors.
        var error = diagnostics.FirstOrDefault(diagnostic => diagnostic.DefaultSeverity == DiagnosticSeverity.Error);
        if (error is null || IsRestored(project))
        {
            return;
        }

        var problem = workspace.Diagnostics.FirstOrDefault(problem => problem.Message.Contains(project.FilePath!, StringComparison.OrdinalIgnoreCase));
        throw new InvalidOperationException(
            $"'{project.FilePath}' could not be loaded completely. Run `dotnet restore` first. ({problem?.Message ?? error.ToString()})");
    }

    // A restore writes project.assets.json, including the errors it ran into, to the obj directory: the one above
    // the project's intermediate output, or the default one if only that output is configured to go elsewhere.
    private static bool IsRestored(Project project)
    {
        var directories = new List<string>();
        for (var path = Path.GetDirectoryName(project.CompilationOutputInfo.AssemblyPath); path is not null; path = Path.GetDirectoryName(path))
        {
            directories.Add(path);
        }

        var assets = directories
            .Append(Path.Combine(Path.GetDirectoryName(project.FilePath)!, "obj"))
            .Select(directory => Path.Combine(directory, "project.assets.json"))
            .FirstOrDefault(File.Exists);

        return assets is not null
            && (JsonNode.Parse(File.ReadAllText(assets))?["logs"] as JsonArray)?.Any(log => log?["level"]?.GetValue<string>() == "Error") != true;
    }

    private static string Relativize(string path, string baseDir) =>
        Path.GetRelativePath(baseDir, Path.GetFullPath(path)).Replace('\\', '/');

    // The cache fingerprint: the project/solution file plus its source (excluding build output).
    private static IEnumerable<string> EnumerateInputs(string projectOrSolutionPath)
    {
        var fullPath = Path.GetFullPath(projectOrSolutionPath);
        yield return fullPath;

        var directory = Path.GetDirectoryName(fullPath);
        if (directory is null)
        {
            yield break;
        }

        foreach (var source in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
        {
            if (!IsBuildOutput(source))
            {
                yield return source;
            }
        }
    }

    private static bool IsBuildOutput(string path)
    {
        var separator = Path.DirectorySeparatorChar;
        return path.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
            || path.Contains($"{separator}obj{separator}", StringComparison.Ordinal);
    }
}
