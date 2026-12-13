using NetArchTest.Rules;

namespace BettererNet;

/// <summary>
/// Factory for architecture tests built on NetArchTest (the maintained eNhancedEdition fork). The
/// failing type names of a rule become the tracked issues, so existing violations are baselined and
/// only new ones fail the test.
/// </summary>
public static class BettererArchTest
{
    /// <summary>Wrap a NetArchTest rule (a function returning its <see cref="TestResult"/>) as a Betterer test.</summary>
    public static BettererTest<List<string>> Create(
        string name,
        Func<TestResult> rule,
        Func<List<string>, bool>? goal = null,
        DateTimeOffset? deadline = null) =>
        new(
            name,
            () => FailingTypeNames(rule()),
            BettererConstraints.SetBased<string>(),
            goal: goal,
            deadline: deadline);

    // Prefer the reflection name so nested types keep the familiar "Outer+Nested" form and names
    // match baselines recorded with the original NetArchTest.Rules (which reported System.Type.FullName).
    private static List<string> FailingTypeNames(TestResult result) =>
        result.FailingTypes?
            .Select(t => t.ReflectionType?.FullName ?? t.FullName)
            .ToList() ?? new List<string>();
}
