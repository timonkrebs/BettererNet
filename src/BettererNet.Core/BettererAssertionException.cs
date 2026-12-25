namespace BettererNet;

/// <summary>
/// Thrown by <see cref="Betterer"/> to fail the current test. Every test framework treats an exception as a failure.
/// </summary>
/// <param name="message">Why the assertion failed.</param>
public sealed class BettererAssertionException(string message) : Exception(message);
