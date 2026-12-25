using System.Globalization;
using Xunit;

namespace BettererNet.Tests;

public sealed class BettererJudgeTests
{
    private const string NotClean = "has no recorded result yet, and its first one is not clean";
    private const string MissedGoal = "did not meet its goal of 0 by 2001-02-03";
    private const string OnlyForNumbers = "finds issues, but BiggerIsBetter and Tolerance are for numbers";
    private const string DoesNotFit = "does not fit its recorded result. If the test changed on purpose, " +
        "replace the result with --update (BETTERER_UPDATE=1 in a test framework)";

    private static readonly BettererTest Test = new("t", () => 0);
    private static readonly BettererTest Bigger = Test with { BiggerIsBetter = true };
    private static readonly BettererTest Late = Test with { Goal = 0, Deadline = new(2001, 2, 3) };

    private static readonly CultureInfo WithComma = new(string.Empty) { NumberFormat = { NumberDecimalSeparator = "," } };

    // The columns: result, recorded result, test, what the run accepts, status, whether it is recorded, why it fails.
    // A text lists issues, so "a b" are two.
    public static TheoryData<object, object?, BettererTest, string, string, bool, string?> Verdicts => new()
    {
        // Somebody has to agree to a first result, unless there is nothing to improve.
        { 5, null, Test, "nothing", "New", false, NotClean },
        { "a", null, Test, "nothing", "New", false, NotClean },
        { 0, null, Bigger, "nothing", "New", false, NotClean },
        { 5, null, Test, "new", "New", true, null },
        { 5, null, Test, "everything", "New", true, null },
        { 0, null, Test, "nothing", "New", true, null },
        { "", null, Test, "nothing", "New", true, null },
        { 5, null, Test with { Goal = 5 }, "nothing", "Complete", true, null },

        { 5, 10, Test, "nothing", "Better", true, null },
        { 10, 10, Test, "nothing", "Same", false, null },
        { 15, 10, Test, "new", "Worse", false, "got worse: 15 instead of 10" },
        { 15, 10, Bigger, "nothing", "Better", true, null },
        { 10, 10, Bigger, "nothing", "Same", false, null },
        { 5, 10, Bigger, "new", "Worse", false, "got worse: 5 instead of 10" },

        // Any new issue is worse, however many were fixed.
        { "a", "a b", Test, "nothing", "Better", true, null },
        { "b a", "a b", Test, "nothing", "Same", false, null },
        { "a b", "a", Test, "new", "Worse", false, "got worse: 1 new issue(s)" },
        { "a c", "a b", Test, "nothing", "Worse", false, "got worse: 1 new issue(s)" },
        { "d e", "a b c", Test, "nothing", "Worse", false, "got worse: 2 new issue(s)" },

        { 12, 10, Test with { Tolerance = 2 }, "nothing", "Same", false, null },
        { 12.5, 10, Test with { Tolerance = 2 }, "nothing", "Worse", false, "got worse: 12.5 instead of 10" },
        { 8, 10, Test with { Tolerance = 2 }, "nothing", "Same", false, null },
        { 7.5, 10, Test with { Tolerance = 2 }, "nothing", "Better", true, null },
        { 7.5, 10, Bigger with { Tolerance = 2 }, "nothing", "Worse", false, "got worse: 7.5 instead of 10" },

        // For a double, 80.2 - 80.1 and 1.1 - 1 are a bit more than 0.1.
        { 80.1, 80.2, Bigger with { Tolerance = 0.1 }, "nothing", "Same", false, null },
        { 1.1, 1, Test with { Tolerance = 0.1 }, "nothing", "Same", false, null },

        // Meeting the goal does not excuse a regression.
        { 0, 10, Test with { Goal = 0 }, "nothing", "Complete", true, null },
        { "", "a", Test with { Goal = 0 }, "nothing", "Complete", true, null },
        { "a b", "a b", Test with { Goal = 2 }, "nothing", "Complete", false, null },
        { 9, 3, Test with { Goal = 10 }, "nothing", "Worse", false, "got worse: 9 instead of 3" },
        { 90, 80, Bigger with { Goal = 90 }, "nothing", "Complete", true, null },
        { 89, 80, Bigger with { Goal = 90 }, "nothing", "Better", true, null },

        // After the deadline, a test fails until it meets the goal, but its progress is recorded.
        { 5, 10, Late, "nothing", "Expired", true, MissedGoal },
        { 10, 10, Late, "nothing", "Expired", false, MissedGoal },
        { 15, 10, Late, "new", "Expired", false, MissedGoal },
        { 5, null, Late, "nothing", "Expired", false, MissedGoal },
        { 5, null, Late, "new", "Expired", true, MissedGoal },
        { 0, 10, Late, "nothing", "Complete", true, null },
        { 5, 10, Late with { Goal = 0.5 }, "nothing", "Expired", true, "did not meet its goal of 0.5 by 2001-02-03" },

        // Nothing excuses a result over budget, and it is never recorded.
        { 15, 20, Test with { Budget = 10 }, "nothing", "Worse", false, "is over budget: 15 instead of at most 10" },
        { 15, null, Test with { Budget = 10 }, "everything", "Worse", false, "is over budget: 15 instead of at most 10" },
        { 15, 20, Late with { Budget = 10 }, "everything", "Worse", false, "is over budget: 15 instead of at most 10" },
        { 15, 15, Test with { Budget = 10, Goal = 20 }, "nothing", "Worse", false, "is over budget: 15 instead of at most 10" },
        { 10, 15, Test with { Budget = 10 }, "nothing", "Better", true, null },
        { "a b c", "a b c", Test with { Budget = 2 }, "nothing", "Worse", false, "is over budget: 3 issue(s) instead of at most 2" },
        { 70, 60, Bigger with { Budget = 80.5 }, "nothing", "Worse", false, "is over budget: 70 instead of at least 80.5" },

        // An update records everything as it is now, also if nothing got worse: issues may have moved.
        { 15, 10, Test, "everything", "Updated", true, null },
        { "a c", "a b", Test, "everything", "Updated", true, null },
        { 9, 3, Test with { Goal = 10 }, "everything", "Updated", true, null },
        { 5, 10, Test, "everything", "Better", true, null },
        { 10, 10, Test, "everything", "Same", true, null },
        { 10, 10, Late, "everything", "Expired", true, MissedGoal },
        { 15, 10, Late, "everything", "Expired", true, MissedGoal },
        { 3, 3, Test with { Goal = 10 }, "everything", "Complete", true, null },

        // Another test had this name before.
        { 5, "a b", Test, "new", "Failed", false, DoesNotFit },
        { "a", 5, Test, "new", "Failed", false, DoesNotFit },
        { 5, "a b", Test, "everything", "New", true, null },

        { "", null, Bigger, "everything", "Failed", false, OnlyForNumbers },
        { "", null, Test with { Tolerance = 1 }, "everything", "Failed", false, OnlyForNumbers },
    };

    [Theory]
    [MemberData(nameof(Verdicts))]
    public void Verdict(object result, object? recorded, BettererTest test, string accepts, string status, bool isRecorded, string? reason)
    {
        CultureInfo.CurrentCulture = WithComma; // The reasons must not depend on the machine.
        var options = new BettererRunOptions { BaseDirectory = ".", AcceptsNew = accepts == "new", Update = accepts == "everything" };

        var run = BettererJudge.Judge(test, ToResult(result)!, ToResult(recorded), options);
        var readOnlyRun = BettererJudge.Judge(test, ToResult(result)!, ToResult(recorded), options with { IsReadOnly = true });

        Assert.Equal((status, isRecorded, reason), (run.Status.ToString(), run.ShouldRecord, run.Reason));
        Assert.Equal((test, reason is not null, reason?.Contains("budget") ?? false), (run.Test, run.IsFailure, run.IsOverBudget));
        Assert.Equal((false, isRecorded), (run.IsOutOfDate, readOnlyRun.IsOutOfDate));
    }

    [Theory]
    [InlineData(-1, "Expired")]
    [InlineData(0, "Better")]
    [InlineData(1, "Better")]
    public void Deadline_IsTheLastDayToMissTheGoal(int daysFromToday, string status)
    {
        DateOnly today;
        BettererRunSummary run;
        do
        {
            today = Today();
            var test = Test with { Goal = 0, Deadline = today.AddDays(daysFromToday) };
            run = BettererJudge.Judge(test, ToResult(5)!, ToResult(10), new() { BaseDirectory = "." });
        }
        while (today != Today()); // Midnight has passed in between, so the deadline was another day.

        Assert.Equal(status, run.Status.ToString());

        static DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow);
    }

    [Fact]
    public void NewIssues_AreListed_UpToALimit()
    {
        var run = BettererJudge.Judge(Test, ToResult("a b c d")!, ToResult("a"), new() { BaseDirectory = "." });

        Assert.Equal(["+ b", "+ c", "+ d"], run.ListNewIssues(limit: 3));
        Assert.Equal(["+ b", "+ c", "... and 1 more"], run.ListNewIssues(limit: 2));
    }

    private static BettererResult? ToResult(object? value) => value switch
    {
        null => null,
        string names => new BettererIssues(names.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => new BettererIssue(name))),
        _ => new BettererNumber(Convert.ToDouble(value, CultureInfo.InvariantCulture)),
    };
}
