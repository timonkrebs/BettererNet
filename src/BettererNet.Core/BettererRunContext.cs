namespace BettererNet;

/// <summary>
/// Options that influence how a test run is evaluated. Tests that get the same instance belong to one run and may
/// share work such as a build, so use a new one for every run. <see cref="BettererRunner"/> does that itself.
/// </summary>
public sealed class BettererRunContext
{
    /// <summary>
    /// When <c>true</c>, a regression is accepted and recorded as the new baseline
    /// (reported as <see cref="BettererRunStatus.Updated"/>) instead of failing.
    /// </summary>
    public bool Update { get; init; }

    /// <summary>The instant used to evaluate test deadlines. Defaults to now.</summary>
    public DateTimeOffset Now { get; init; } = DateTimeOffset.UtcNow;

    internal BettererRunContext Copy() => (BettererRunContext)MemberwiseClone();
}
