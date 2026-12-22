using System.Collections.Frozen;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BettererNet;

/// <summary>
/// Turnkey preset for incrementally adopting nullable reference types: a <see cref="BettererProjectTest"/>
/// over a real project, filtered to nullable warnings, with a goal of zero. Enable
/// <c>&lt;Nullable&gt;enable&lt;/Nullable&gt;</c> in the project, baseline the existing warnings, then
/// burn them down.
/// </summary>
public static class BettererNullableTest
{
    // The compiler's own "nullable" group: exactly what <WarningsAsErrors>nullable</WarningsAsErrors> covers.
    private static readonly FrozenSet<string> NullableIds = CSharpCommandLineParser.Default
        .Parse(["/warnaserror:nullable"], baseDirectory: null, sdkDirectory: null)
        .CompilationOptions.SpecificDiagnosticOptions.Keys.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Track the project's nullable warnings (defaults to a goal of zero — fully adopted).</summary>
    public static BettererTest<BettererFileIssues> Create(
        string name,
        string projectPath,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null) =>
        BettererProjectTest.FromProject(name, projectPath, IsNullableWarning, goal: goal ?? BettererFileTest.NoIssues, deadline: deadline);

    /// <summary>
    /// Whether the diagnostic belongs to the compiler's nullable warnings. Its severity does not matter as
    /// long as it is reported: with <c>TreatWarningsAsErrors</c> these warnings arrive as errors.
    /// </summary>
    public static bool IsNullableWarning(Diagnostic diagnostic) =>
        diagnostic.Severity != DiagnosticSeverity.Hidden && NullableIds.Contains(diagnostic.Id);
}
