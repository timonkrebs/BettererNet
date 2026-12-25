using NetArchTest.Rules;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererArchTestTests : TestInDirectory
{
    // Breaks the rule below, as BadlyNamedContract does.
    private interface NestedContract;

    [Fact]
    public async Task TypesThatBreakTheRule_AreIssues()
    {
        var issues = await FindAsync(BettererArchTest.Create("interfaces", () =>
            Types.InAssembly(typeof(BettererArchTestTests).Assembly)
                .That().AreInterfaces().And().HaveNameEndingWith("Contract")
                .Should().HaveNameStartingWith("I")
                .GetResult()));

        Assert.Equal(
            ["BettererNet.Tests.BadlyNamedContract", "BettererNet.Tests.BettererArchTestTests+NestedContract"],
            issues.Select(issue => issue.ToString()));
    }

    [Fact]
    public async Task PassingRule_IsClean() =>
        Assert.Empty(await FindAsync(BettererArchTest.Create("this class", () =>
            Types.InAssembly(typeof(BettererArchTestTests).Assembly)
                .That().HaveName(nameof(BettererArchTestTests))
                .Should().BePublic()
                .GetResult())));

    // After a namespace is renamed, for example. All types that break the rule would seem to be fixed.
    [Fact]
    public async Task RuleThatSelectsNoTypes_Fails_InsteadOfLookingClean()
    {
        var namespaces = await RunAsync(BettererArchTest.Create("no namespace", () =>
            Types.InAssembly(typeof(BettererArchTestTests).Assembly).That().ResideInNamespace("Renamed").Should().BePublic().GetResult()));
        var assemblies = await RunAsync(BettererArchTest.Create("no assembly", () => Types.InAssemblies([]).Should().BePublic().GetResult()));

        Assert.Equal("failed: The rule selects no types, so it checks nothing.", namespaces.Reason);
        Assert.Equal(namespaces.Reason, assemblies.Reason);
    }

    // For these rules, NetArchTest does not tell which types it has selected.
    [Fact]
    public async Task RuleForSlices_Works()
    {
        var issues = await FindAsync(BettererArchTest.Create("slices", () =>
            Types.InAssembly(typeof(BettererArchTestTests).Assembly).Slice().ByNamespacePrefix("BettererNet.Tests.Slices").Should().NotHaveDependenciesBetweenSlices().GetResult()));

        Assert.Equal(["BettererNet.Tests.Slices.Orders.Order"], issues.Select(issue => issue.Message));
    }
}

public interface BadlyNamedContract;
