using System.IO.Enumeration;
using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// Factory for tests that build a project or solution and track what the C# or Visual Basic compiler and the
/// analyzers report, for all projects together. Use it to adopt nullable reference types or a stricter
/// analyzer rule step by step.
/// </summary>
/// <remarks>
/// The build is a normal <c>dotnet build</c> in place, so it only compiles what changed, and the tests of one
/// run share it. Inside <c>dotnet test</c>, do not build the solution the test project belongs to: that
/// rebuilds files that are in use. Run such a test with the <c>betterernet</c> CLI.
/// </remarks>
public static class BettererBuildTest
{
    // The compiler's own "nullable" group: exactly what <WarningsAsErrors>nullable</WarningsAsErrors> covers.
    internal static readonly HashSet<string> NullableWarnings =
    [
        "CS8597", "CS8600", "CS8601", "CS8602", "CS8603", "CS8604", "CS8605", "CS8607", "CS8608", "CS8609",
        "CS8610", "CS8611", "CS8612", "CS8613", "CS8614", "CS8615", "CS8616", "CS8617", "CS8618", "CS8619",
        "CS8620", "CS8621", "CS8622", "CS8624", "CS8625", "CS8629", "CS8631", "CS8632", "CS8633", "CS8634",
        "CS8643", "CS8644", "CS8645", "CS8655", "CS8667", "CS8669", "CS8670", "CS8714", "CS8762", "CS8763",
        "CS8764", "CS8765", "CS8766", "CS8767", "CS8768", "CS8769", "CS8770", "CS8774", "CS8775", "CS8776",
        "CS8777", "CS8819", "CS8824", "CS8825", "CS8847", "CS9158", "CS9159", "CS9264",
    ];

    // An analyzer crashed or was not loaded, so its findings are missing (C# and Visual Basic).
    private static readonly HashSet<string> IncompleteAnalysis =
        ["AD0001", "CS8032", "CS8034", "CS8850", "CS9057", "BC42376", "BC42378", "BC42503", "BC42506"];

    /// <summary>Create a test from a build.</summary>
    /// <param name="name">The key the result is stored under in the results file.</param>
    /// <param name="projectPath">The project or solution to build, or the directory that holds it.</param>
    /// <param name="diagnostics">
    /// The diagnostic IDs to track. <c>*</c> stands for any characters, as in <c>CA18*</c>, and <c>nullable</c>
    /// for all warnings about nullable reference types. They count whatever their severity, so a rule can stay a
    /// suggestion while the code adopts it. By default, every warning counts. An analyzer that crashes or cannot
    /// be loaded always counts, because its findings are missing.
    /// </param>
    /// <param name="configuration">The configuration to build. Defaults to the one <c>dotnet build</c> uses, normally <c>Debug</c>.</param>
    /// <param name="goal">Optional predicate that marks the test complete once it holds (e.g. <see cref="BettererFileTest.NoIssues"/>).</param>
    /// <param name="deadline">Optional date after which the test fails until the goal is met.</param>
    /// <param name="baseDirectory">
    /// File paths are stored relative to this directory, so that the results file fits every machine. Defaults
    /// to the directory of the project or solution.
    /// </param>
    public static IBettererTest Create(
        string name,
        string projectPath,
        IReadOnlyCollection<string>? diagnostics = null,
        string? configuration = null,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        string? baseDirectory = null)
    {
        var project = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectPath));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory ?? DotnetBuild.DirectoryOf(project)));
        return new BuildTest(name, new DotnetBuild(project, configuration, root), diagnostics, goal, deadline);
    }

    private sealed class BuildTest(
        string name,
        DotnetBuild build,
        IReadOnlyCollection<string>? diagnostics,
        Func<BettererFileIssues, bool>? goal,
        DateTimeOffset? deadline) : IBettererTest
    {
        public string Name => name;

        public bool IsSkipped => false;

        // Only the project knows which files a build reads. The build skips what is up to date by itself.
        public string? ComputeFingerprint() => null;

        public Task<BettererRunSummary> RunAsync(
            JsonNode? baselineValue,
            BettererRunContext context,
            CancellationToken cancellationToken = default) =>
            BettererFileTest
                .Create(name, token => CollectAsync(context, token), goal, deadline)
                .RunAsync(baselineValue, context, cancellationToken);

        private async Task<BettererFileIssues> CollectAsync(BettererRunContext context, CancellationToken cancellationToken)
        {
            var results = await build.RunAsync(context, cancellationToken).ConfigureAwait(false);

            // The compiler sees a file once per target framework, and once per project that links to it.
            var issues = new BettererFileIssues { BaseDirectory = build.BaseDirectory };
            foreach (var (file, line, column, length, message) in results
                .Where(IsTracked)
                .Select(result => (result.File!, result.Line, result.Column, result.Length, result.Message))
                .Distinct()
                .OrderBy(issue => issue.Line))
            {
                issues.Add(file, line, column, length, message);
            }

            return issues;
        }

        private bool IsTracked(SarifResult result)
        {
            if (diagnostics is not { Count: > 0 })
            {
                return result.Level is "warning" or "error";
            }

            var id = result.RuleId ?? string.Empty;
            return IncompleteAnalysis.Contains(id) || diagnostics.Any(pattern =>
                pattern.Equals("nullable", StringComparison.OrdinalIgnoreCase)
                    ? NullableWarnings.Contains(id)
                    : FileSystemName.MatchesSimpleExpression(pattern, id));
        }
    }
}
