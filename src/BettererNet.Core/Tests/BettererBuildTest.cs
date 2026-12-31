namespace BettererNet;

/// <summary>
/// Builds a project or solution and tracks what the C# or Visual Basic compiler and the analyzers report, for all projects
/// together. Use it to adopt nullable reference types or a stricter analyzer rule step by step.
/// </summary>
/// <remarks>
/// The build is a normal <c>dotnet build</c> in place, so it only compiles what changed, and the tests of one run share it.
/// Inside <c>dotnet test</c>, do not build the solution the test project belongs to: that rebuilds files that are in use.
/// Run such a test from the command line.
/// </remarks>
public static class BettererBuildTest
{
    // An analyzer crashed or was not loaded, so its findings are missing (C# and Visual Basic).
    private static readonly DiagnosticFilter IncompleteAnalysis =
        new(["AD0001", "AD0002", "CS8032", "CS8034", "CS8850", "CS9057", "BC42376", "BC42378", "BC42503", "BC42506"]);

    /// <summary>Create a test in which every diagnostic of a build is an issue.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="projectPath">
    /// The project or solution to build, or the directory that holds it. A relative path starts at
    /// <see cref="BettererRunContext.BaseDirectory"/>.
    /// </param>
    /// <param name="diagnostics">
    /// The diagnostic IDs to track. <c>*</c> stands for any characters, as in <c>CA18*</c>, and <c>nullable</c> for all
    /// warnings about nullable reference types. A rule can stay a suggestion while the code adopts it, but the test fails if
    /// it is off in every project, or if no analyzer knows it. By default, every warning counts. An analyzer that crashes or
    /// cannot be loaded always counts, because its findings are missing.
    /// </param>
    /// <param name="configuration">The configuration to build. Defaults to the one <c>dotnet build</c> uses, normally <c>Debug</c>.</param>
    /// <exception cref="ArgumentException">One of them is no diagnostic ID, or the list is empty.</exception>
    public static BettererTest Create(
        string name, string projectPath, IEnumerable<string>? diagnostics = null, string? configuration = null)
    {
        var filter = diagnostics is null ? null : new DiagnosticFilter(diagnostics);
        return new BettererTest(name, async context =>
        {
            var build = new DotnetBuild(Path.TrimEndingDirectorySeparator(context.GetFullPath(projectPath)), configuration, context);
            var result = await context.ShareAsync(build, build.RunAsync).ConfigureAwait(false);
            var problems = (filter?.Ids ?? []).Select(result.ExplainMissing).OfType<string>().ToList();
            if (problems.Count > 0)
            {
                // The reason can be an analyzer that was not loaded.
                var reasons = result.Issues.Where(issue => IncompleteAnalysis.Includes(issue.Rule)).DistinctBy(issue => issue.Rule);
                throw new InvalidOperationException(string.Join(' ', problems.Concat(reasons.Select(issue => issue.Text))));
            }

            return result.Issues.Where(issue => IncompleteAnalysis.Includes(issue.Rule) ||
                (filter?.Includes(issue.Rule) ?? issue.Level is "warning" or "error"));
        });
    }
}
