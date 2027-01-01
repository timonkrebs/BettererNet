using System.Text.RegularExpressions;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererMarkdownReporterTests : ReporterTest
{
    private string MarkdownPath => PathOf("reports/betterer.md");

    private BettererMarkdownReporter Reporter => new(MarkdownPath);

    private void AssertMarkdown(string expected) =>
        Assert.Equal(expected, File.ReadAllText(MarkdownPath), ignoreLineEndingDifferences: true);

    [Fact]
    public async Task Summary_HasAVerdict_ATable_TheReasons_AndTheNewIssues()
    {
        await ReportEverythingAsync(Reporter);

        AssertMarkdown("""
            ## Betterer: FAILED

            | Test | Status | Result |
            | --- | --- | --- |
            | Nullable warnings | worse | 1 -> 2 |
            | Installer in MB | worse | 3.5 -> 4.25 |
            | TODOs | worse | 2 -> 3 |
            | Coverage | worse | 71.5 |
            | Seconds to start | expired | 1.5 |
            | Layers | expired | 1 -> 2 |
            | Hits per line | failed |  |
            | Goto | new | 1 |
            | Async void | better | 10.5 -> 7 |
            | Suppressions | same | 4 |
            | Console | complete | 0 |
            | Format | skipped |  |

            - **Nullable warnings** got worse: 1 new issue(s)
            - **Installer in MB** got worse: 4.25 instead of 3.5
            - **TODOs** is over budget: 3 issue(s) instead of at most 2
            - **Coverage** is over budget: 71.5 instead of at least 80.5
            - **Seconds to start** did not meet its goal of 0.5 by 2020-01-31: 1.5
            - **Layers** did not meet its goal of 0 by 2020-01-31: 2 issue(s)
            - **Hits per line** failed: NaN cannot be compared with other numbers.

            ### New issues

            - `src/B.cs:14:20 CS8603: Possible null reference return.` (Nullable warnings)
            - `c` (TODOs)
            - `App.Price` (Layers)

            """);
    }

    [Fact]
    public async Task PassingSuite_IsReportedAsOk()
    {
        Write("reports/betterer.md", "The summary of the last run, which was longer than this one.".PadRight(1000));
        await RunAsync(new BettererTest("Coverage", _ => 3));

        await ReportAsync(Reporter, [new("Coverage", _ => 3)], isReadOnly: true);

        AssertMarkdown("""
            ## Betterer: OK

            | Test | Status | Result |
            | --- | --- | --- |
            | Coverage | same | 3 |

            """);
    }

    [Fact]
    public async Task OutOfDateResultsFile_IsReportedAsFailed_WithTheWayToFixIt()
    {
        await RunAsync(new BettererTest("Async_void", _ => 2));

        await ReportAsync(Reporter, [new("Async_void", _ => 1)], isReadOnly: true);

        // The command is code. The name is not, so it needs the backslash.
        AssertMarkdown("""
            ## Betterer: FAILED

            | Test | Status | Result |
            | --- | --- | --- |
            | Async\_void | better | 2 -> 1 |

            - The results file is out of date for 1 test(s): Async\_void. Run `betterernet start` and commit the updated results file.

            """);
    }

    [Fact]
    public async Task ResultsWithoutATest_AreMentioned()
    {
        var suite = await ReportAsync(Reporter, [new("Coverage", _ => 3)]);

        Reporter.ReportSuite(suite with { Orphans = ["Async_void", "Console"] });

        AssertMarkdown("""
            ## Betterer: OK

            | Test | Status | Result |
            | --- | --- | --- |
            | Coverage | new | 3 |

            - The results file has results of 2 test(s) that do not exist any more: Async\_void, Console. If you do not need them, run `betterernet start --update` to remove them.

            """);
    }

    [Fact]
    public async Task SpecialCharacters_StayText()
    {
        await RecordNothingAsync("No [x](y) | List<T>");

        await ReportAsync(Reporter,
        [
            new("No [x](y) | List<T>", _ => [new("`a` | <b> &lt; ~c~ \\\r\n# d") { File = "_e_/*f*.cs", Line = 1, Column = 2 }]),
            new("Broken", _ => Task.FromException<BettererResult>(new IOException("<no>\nreport: *.cs & `~\\_x`"))),
        ]);

        AssertMarkdown("""
            ## Betterer: FAILED

            | Test | Status | Result |
            | --- | --- | --- |
            | No \[x\](y) \| List\<T\> | worse | 0 -> 1 |
            | Broken | failed |  |

            - **No \[x\](y) \| List\<T\>** got worse: 1 new issue(s)
            - **Broken** failed: \<no\> report: \*.cs \& \`\~\\\_x\`

            ### New issues

            - ``_e_/*f*.cs:1:2 `a` | <b> &lt; ~c~ \ # d`` (No \[x\](y) \| List\<T\>)

            """);
    }

    [Fact]
    public async Task LineNumbers_DoNotTurnIntoEmoji()
    {
        await RecordNothingAsync("No TODOs");

        await ReportAsync(Reporter, [new("No TODOs", _ => [new("TODO") { File = "A.cs", Line = 100, Column = 5 }])]);

        // GitHub shows a picture for :100:, unless it is code.
        Assert.DoesNotContain(":100:", Regex.Replace(File.ReadAllText(MarkdownPath), "`.*?`", string.Empty));
    }

    // GitHub would tell the account with that name about the report, unless it is code.
    [Fact]
    public async Task NameOfATest_IsNotTheNameOfAPerson()
    {
        await RecordNothingAsync("No @media");

        await ReportAsync(Reporter, [new("No @media", _ => [new("@media print") { File = "a.css" }])]);

        Assert.DoesNotContain("@media", Regex.Replace(File.ReadAllText(MarkdownPath), "`.*?`", string.Empty), StringComparison.Ordinal);
    }

    // Code ends at the first fence that has the length of the one it started with.
    [Theory]
    [InlineData("a", "`a`")]
    [InlineData("a `b` c", "``a `b` c``")]
    [InlineData("a ``b`` `c` d", "```a ``b`` `c` d```")]
    [InlineData("`a", "`` `a ``")]
    [InlineData("a`", "`` a` ``")]
    public async Task Issue_IsCode_WhateverItContains(string message, string expected)
    {
        await RecordNothingAsync("T");

        await ReportAsync(Reporter, [new("T", _ => [message])]);

        Assert.EndsWith($"\n- {expected} (T)\n", File.ReadAllText(MarkdownPath));
    }

    [Theory]
    [InlineData(50, "T50")]
    [InlineData(52, "... and 2 more")]
    public async Task LongListOfNewIssues_IsCutShort(int count, string lastLine)
    {
        await RecordNothingAsync("Layers");

        await ReportAsync(Reporter, [new("Layers", _ => Enumerable.Range(1, count).Select(i => $"T{i:D2}"))]);

        var markdown = File.ReadAllText(MarkdownPath);
        Assert.Contains("T50", markdown);
        Assert.DoesNotContain("T51", markdown);
        Assert.Contains(lastLine, markdown.TrimEnd().Split('\n')[^1]);
    }
}
