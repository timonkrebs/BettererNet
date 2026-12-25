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
        Assert.Empty(await FindAsync(BettererArchTest.Create("classes", () =>
            Types.InAssembly(typeof(BettererArchTestTests).Assembly)
                .That().HaveNameStartingWith("ZzNonExistentPrefix")
                .Should().BePublic()
                .GetResult())));
}

public interface BadlyNamedContract;
