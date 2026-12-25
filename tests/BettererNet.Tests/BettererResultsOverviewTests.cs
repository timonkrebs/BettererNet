using Xunit;

namespace BettererNet.Tests;

public sealed class BettererResultsOverviewTests : TestInDirectory
{
    private static void AssertOverview(string expected, BettererResult result, BettererTest? test = null)
    {
        var output = new StringWriter();
        BettererResultsOverview.Write(output, "Test", result, test);
        Assert.Equal(expected, output.ToString().TrimEnd(), ignoreLineEndingDifferences: true);
    }

    // A rule whose messages differ is listed without a message.
    [Fact]
    public void Issues_AreCountedByRule_AndByFolder() => AssertOverview(
        """
          - Test (owner: @platform-team): 7 issue(s) across 4 file(s), budget: 50
              Most frequent:
                3  CS0219
                2  CS8602: Dereference of a possibly null reference.
                2  TODO
              Most affected:
                6  src
                3    A.cs
                2    B.cs
                1    Web/Cart.cs
                1  Program.cs
        """,
        new BettererIssues(
        [
            new("TODO") { File = "Program.cs", Line = 1 },
            new("TODO") { File = "src/Web/Cart.cs", Line = 1 },
            new("Dereference of a possibly null reference.") { File = "src/A.cs", Line = 1, Rule = "CS8602" },
            new("Dereference of a possibly null reference.") { File = "src/A.cs", Line = 2, Rule = "CS8602" },
            new("The variable 'a' is assigned but its value is never used") { File = "src/A.cs", Line = 3, Rule = "CS0219" },
            new("The variable 'b' is assigned but its value is never used") { File = "src/B.cs", Line = 1, Rule = "CS0219" },
            new("The variable 'c' is assigned but its value is never used") { File = "src/B.cs", Line = 2, Rule = "CS0219" },
        ]),
        new BettererTest("Test", _ => 0) { Owner = "@platform-team", Budget = 50 });

    [Fact]
    public void Names_AreCountedByNamespace() => AssertOverview(
        """
          - Test: 2 issue(s)
              Most affected:
                2  App
                1    Cart
                1    Order
        """,
        new BettererIssues([new("App.Order"), new("App.Cart")]));

    [Fact]
    public void OnlyTheLargestNumbers_AreListed()
    {
        // The module M03 has three files with an issue of the rule R03, and so on.
        var issues =
            from module in Enumerable.Range(1, 11)
            from file in Enumerable.Range(1, module)
            select new BettererIssue($"{(module == 11 ? new string('x', 200) : "The same")}\nDetails {file}")
            {
                File = $"src/App/M{module:D2}/{file}.cs",
                Line = 1,
                Rule = $"R{module:D2}",
            };

        // `src` has nothing but `App`, and the only file of `M01` is among the 67 others.
        AssertOverview(
            $"""
              - Test: 66 issue(s) across 66 file(s)
                  Most frequent:
                    11  R11: {new string('x', 95)}...
                    10  R10: The same
                     9  R09: The same
                     8  R08: The same
                     7  R07: The same
                     6  R06: The same
                     5  R05: The same
                     4  R04: The same
                     3  R03: The same
                     2  R02: The same
                    ... and 1 more
                  Most affected:
                    66  src/App
                    11    M11
                    10    M10
                     9    M09
                     8    M08
                     7    M07
                     6    M06
                     5    M05
                     4    M04
                     3    M03
                    ... and 67 more
            """,
            new BettererIssues(issues));
    }

    // The lines after it often name something in the code, so they differ from issue to issue.
    [Fact]
    public void OnlyTheFirstLineOfAMessage_Counts() => AssertOverview(
        """
          - Test: 2 issue(s) across 1 file(s)
              Most frequent:
                2  Too complex
              Most affected:
                2  A.cs
        """,
        new BettererIssues([new("Too complex\nin Load()") { File = "A.cs", Line = 1 }, new("Too complex\nin Save()") { File = "A.cs", Line = 9 }]));

    [Fact]
    public void OnlyTheFirstLineOfAMessage_Counts_AlsoWithoutAFile() => AssertOverview(
        """
          - Test: 2 issue(s)
              Most frequent:
                2  Too complex
        """,
        new BettererIssues([new("Too complex\nin Load()"), new("Too complex\nin Save()")]));

    [Theory]
    [InlineData("src/App.Core/App.Core.csproj", "src/App/App.csproj")]
    [InlineData("App.csproj", "src/App/App.csproj")]
    [InlineData("App.Core 1.0.1", "App.Core 1.0.2")]
    public void NamesThatAreNoTypes_AreShownAsTheyAre(string first, string second) => AssertOverview(
        $"""
          - Test: 2 issue(s)
              Most frequent:
                1  {first}
                1  {second}
        """,
        new BettererIssues([new(first), new(second)]));

    // Such as errors about the whole project. They are no types, so their dots mean nothing.
    [Fact]
    public void IssuesWithARuleButNoFile_AreCountedByRule() => AssertOverview(
        """
          - Test: 3 issue(s)
              Most frequent:
                2  NU1903: Package 'A.B' has a known vulnerability.
                1  CS5001: No entry point.
        """,
        new BettererIssues(
        [
            new("Package 'A.B' has a known vulnerability.") { Rule = "NU1903" },
            new("Package 'A.B' has a known vulnerability.") { Rule = "NU1903", Line = 1 },
            new("No entry point.") { Rule = "CS5001" },
        ]));

    [Fact]
    public void WithoutIssues_ThereIsNothingToList()
    {
        AssertOverview("  - Test: 120", new BettererNumber(120));
        AssertOverview("  - Test: 0 issue(s)", new BettererIssues([]));
    }

    // Such results come from older versions, in which a test could record anything.
    [Theory]
    [InlineData("""{"src/a.cs":["Too long",3,null],"src/b.cs":1}""")]
    [InlineData("[1,2]")]
    [InlineData("\"ok\"")]
    public void OtherResults_AreShownAsTheyAre(string result)
    {
        Write(".betterer.results", $$"""{ "version": 2, "results": { "Test": {{result}} } }""");

        AssertOverview($"  - Test: {result}", Recorded("Test")!);
    }
}
