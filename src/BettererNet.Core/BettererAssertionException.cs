namespace BettererNet;

/// <summary>
/// Thrown by a test-framework adapter to fail the current test. Every framework treats an exception as a
/// failure, so an adapter that throws this one works with any version of its framework.
/// </summary>
/// <param name="message">Why the assertion failed.</param>
public sealed class BettererAssertionException(string message) : Exception(message);
