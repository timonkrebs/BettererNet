using NetArchTest.Rules;

namespace BettererNet;

/// <summary>Enforces the architecture step by step, with rules for NetArchTest (the maintained eNhancedEdition fork).</summary>
public static class BettererArchTest
{
    /// <summary>Create a test in which every type that breaks a rule is an issue.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="rule">Returns the result of the rule, which ends with <c>GetResult()</c>.</param>
    public static BettererTest Create(string name, Func<TestResult> rule) => new(name, _ => Check(rule()));

    private static IEnumerable<string> Check(TestResult result)
    {
        // A rule for slices never says how many types it loaded and selected.
        if (!result.LoadedAssemblies.Any() || (result.LoadedTypes.Any() && !result.SelectedTypesForTesting.Any()))
        {
            throw new InvalidOperationException("The rule selects no types, so it checks nothing.");
        }

        // NetArchTest separates a nested type with a slash, but reflection and the documentation of .NET with a plus.
        return result.FailingTypes.Select(type => type.FullName.Replace('/', '+'));
    }
}
