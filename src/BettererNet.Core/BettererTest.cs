namespace BettererNet;

/// <summary>
/// Something to measure in every run. A test passes as long as its result is not worse than the recorded one, and
/// progress is recorded.
/// </summary>
/// <remarks>
/// Set the options when you create a test, or afterwards with <c>test with { Goal = 0 }</c>.
/// </remarks>
public sealed record BettererTest
{
    /// <summary>Create a test that finds issues, for example in files. It fails as soon as there is a new one.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="find">Returns the current issues.</param>
    public BettererTest(string name, Func<BettererRunContext, IEnumerable<BettererIssue>> find)
        : this(name, context => Task.FromResult(find(context)))
    {
    }

    /// <inheritdoc cref="BettererTest(string, Func{BettererRunContext, IEnumerable{BettererIssue}})" />
    public BettererTest(string name, Func<BettererRunContext, Task<IEnumerable<BettererIssue>>> find)
        : this(name, async Task<BettererResult> (context) => new BettererIssues(await find(context).ConfigureAwait(false)))
    {
    }

#nullable disable annotations // so that every kind of lambda can return names that may be null, such as `Type.FullName`
    /// <summary>Create a test that finds names, for example of types that break a rule. It fails as soon as there is a new one.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="find">Returns the current names. The same name counts once, and the full path of a file becomes a relative one.</param>
    public BettererTest(string name, Func<BettererRunContext, IEnumerable<string>> find)
        : this(name, context => Task.FromResult(find(context)))
    {
    }

    /// <inheritdoc cref="BettererTest(string, Func{BettererRunContext, IEnumerable{string}})" />
    public BettererTest(string name, Func<BettererRunContext, Task<IEnumerable<string>>> find)
        : this(name, async Task<IEnumerable<BettererIssue>> (context) => (await find(context).ConfigureAwait(false))
            // A full path is another one on every machine.
            .Select(found => File.Exists(found) && Path.IsPathFullyQualified(found) ? context.MakePortable(found) : found)
            .Select(found => new BettererIssue(found))
            .Distinct())
    {
    }
#nullable restore annotations

    /// <summary>Create a test that measures a number. It fails when the number goes up, or down with <see cref="BiggerIsBetter"/>.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="measure">Returns the current number.</param>
    public BettererTest(string name, Func<BettererRunContext, double> measure)
        : this(name, context => Task.FromResult(measure(context)))
    {
    }

    /// <inheritdoc cref="BettererTest(string, Func{BettererRunContext, double})" />
    public BettererTest(string name, Func<BettererRunContext, Task<double>> measure)
        : this(name, async Task<BettererResult> (context) => new BettererNumber(await measure(context).ConfigureAwait(false)))
    {
    }

    internal BettererTest(string name, Func<BettererRunContext, Task<BettererResult>> measure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        MeasureAsync = measure;
    }

    /// <summary>The name of the test. Its result is recorded under this name.</summary>
    public string Name { get; }

    /// <summary>The number, or the number of issues, at which the test is complete.</summary>
    public double? Goal { get; init; }

    /// <summary>The last day on which the test may miss its <see cref="Goal"/>. After that day, in UTC, it fails.</summary>
    public DateOnly? Deadline { get; init; }

    /// <summary>
    /// The worst number, or the highest number of issues, that is acceptable, whatever is recorded. A result over budget
    /// fails and is never recorded.
    /// </summary>
    public double? Budget { get; init; }

    /// <summary>The person or team who takes care of the issues. The console names them.</summary>
    public string? Owner { get; init; }

    /// <summary>Whether to leave the test out for now. What is recorded stays.</summary>
    public bool IsSkipped { get; init; }

    /// <summary>Whether a bigger number is better, as for test coverage. By default, a smaller one is.</summary>
    public bool BiggerIsBetter { get; init; }

    /// <summary>How far a number may be from the recorded one and still count as the same, if it varies from run to run.</summary>
    public double Tolerance { get; init; }

    internal Func<BettererRunContext, Task<BettererResult>> MeasureAsync { get; }
}
