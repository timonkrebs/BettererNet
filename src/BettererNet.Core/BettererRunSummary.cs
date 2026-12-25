using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>The result of running a single Betterer test.</summary>
public sealed class BettererRunSummary
{
    /// <summary>The name of the test that ran.</summary>
    public required string Name { get; init; }

    /// <summary>How the run ended relative to the baseline.</summary>
    public required BettererRunStatus Status { get; init; }

    /// <summary>The serialized current result, or <c>null</c> for skipped/failed runs.</summary>
    public JsonNode? Result { get; init; }

    /// <summary>The directory that the file paths in <see cref="Result"/> are relative to, if the test names one.</summary>
    public string? BaseDirectory { get; init; }

    /// <summary>The serialized baseline the result was compared against, if any.</summary>
    public JsonNode? Baseline { get; init; }

    /// <summary>Whether the runner should persist <see cref="Result"/> as the new baseline.</summary>
    public bool ShouldUpdateResults { get; init; }

    /// <summary>The exception thrown by the test function, if <see cref="Status"/> is <see cref="BettererRunStatus.Failed"/>.</summary>
    public Exception? Error { get; init; }

    /// <summary>The date by which the test has to meet its goal, if it has one.</summary>
    public DateTimeOffset? Deadline { get; init; }

    /// <summary>The owner (person or team) responsible for this test's debt, if it was tagged.</summary>
    public string? Owner { get; init; }

    /// <summary>The configured issue budget (a hard ceiling), if any.</summary>
    public int? Budget { get; init; }

    /// <summary>Whether the result exceeded its <see cref="Budget"/> — which forces the run to fail.</summary>
    public bool IsOverBudget { get; init; }

    /// <summary>Whether this run should fail the suite.</summary>
    public bool IsFailure => Status is BettererRunStatus.Worse or BettererRunStatus.Failed or BettererRunStatus.Expired;

    /// <summary>Why the run failed, in one sentence. <c>null</c> if it did not fail.</summary>
    public string? Reason => this switch
    {
        { Status: BettererRunStatus.Failed } => $"'{Name}' failed: {Error?.Message}",
        { Status: BettererRunStatus.Expired } => FormattableString.Invariant($"'{Name}' did not meet its goal by its deadline of {Deadline:yyyy-MM-dd}."),
        { IsOverBudget: true } => $"'{Name}' is over budget: {BettererCount.Of(Result)} exceeds the budget of {Budget}.",
        { Status: BettererRunStatus.Worse } => $"'{Name}' got worse{(Result is JsonValue ? $": {Result.ToJsonString()} instead of {Baseline?.ToJsonString()}" : string.Empty)}.",
        _ => null,
    };

    /// <summary>Create the summary for a test that was skipped.</summary>
    public static BettererRunSummary Skipped(string name) =>
        new() { Name = name, Status = BettererRunStatus.Skipped, ShouldUpdateResults = false };

    /// <summary>Create the summary for a test whose function threw <paramref name="error"/>.</summary>
    public static BettererRunSummary Failed(string name, Exception error) =>
        new() { Name = name, Status = BettererRunStatus.Failed, Error = error, ShouldUpdateResults = false };
}
