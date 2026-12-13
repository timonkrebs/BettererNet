namespace BettererNet;

/// <summary>A single issue found within a file by a <see cref="BettererFileTest"/>.</summary>
public sealed record BettererFileIssue
{
    /// <summary>The 1-based line the issue starts on.</summary>
    public required int Line { get; init; }

    /// <summary>The 1-based column the issue starts at.</summary>
    public required int Column { get; init; }

    /// <summary>The length of the flagged span in characters, or 0 when the source does not report one.</summary>
    public required int Length { get; init; }

    /// <summary>A human-readable description of the issue.</summary>
    public required string Message { get; init; }

    /// <summary>
    /// A stable, line-independent fingerprint of the issue so it can be matched across runs even
    /// when surrounding code moves it to a different line.
    /// </summary>
    public required string Hash { get; init; }
}
