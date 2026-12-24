using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// A Betterer test: a function producing a result of type <typeparamref name="T"/>, a
/// <see cref="BettererConstraint{T}"/> comparing it to the baseline, and an optional goal and
/// deadline. This is the generic backbone every test type (counting, file, etc.) builds on.
/// </summary>
public sealed class BettererTest<T> : IBettererTest
{
    private readonly Func<CancellationToken, Task<T>> _test;
    private readonly BettererConstraint<T> _constraint;
    private readonly IBettererSerializer<T> _serializer;
    private readonly Func<T, bool>? _goal;
    private readonly DateTimeOffset? _deadline;
    private readonly Func<string?>? _fingerprint;

    /// <summary>Create a test from an asynchronous function.</summary>
    /// <param name="name">The key the result is stored under in the results file.</param>
    /// <param name="test">Produces the current result.</param>
    /// <param name="constraint">Compares the current result with the baseline.</param>
    /// <param name="serializer">Converts the result to and from JSON. Defaults to <see cref="JsonBettererSerializer{T}"/>.</param>
    /// <param name="goal">Optional predicate that marks the test complete once it holds.</param>
    /// <param name="deadline">Optional date after which the test fails until the goal is met.</param>
    /// <param name="isSkipped">Whether the test is skipped rather than run.</param>
    /// <param name="fingerprint">Optional fingerprint of the test's inputs; lets the run cache skip the test while they are unchanged.</param>
    public BettererTest(
        string name,
        Func<CancellationToken, Task<T>> test,
        BettererConstraint<T> constraint,
        IBettererSerializer<T>? serializer = null,
        Func<T, bool>? goal = null,
        DateTimeOffset? deadline = null,
        bool isSkipped = false,
        Func<string?>? fingerprint = null)
    {
        Name = name;
        _test = test;
        _constraint = constraint;
        _serializer = serializer ?? JsonBettererSerializer<T>.Instance;
        _goal = goal;
        _deadline = deadline;
        IsSkipped = isSkipped;
        _fingerprint = fingerprint;
    }

    /// <summary>Create a test from a synchronous function.</summary>
    /// <param name="name">The key the result is stored under in the results file.</param>
    /// <param name="test">Produces the current result.</param>
    /// <param name="constraint">Compares the current result with the baseline.</param>
    /// <param name="serializer">Converts the result to and from JSON. Defaults to <see cref="JsonBettererSerializer{T}"/>.</param>
    /// <param name="goal">Optional predicate that marks the test complete once it holds.</param>
    /// <param name="deadline">Optional date after which the test fails until the goal is met.</param>
    /// <param name="isSkipped">Whether the test is skipped rather than run.</param>
    /// <param name="fingerprint">Optional fingerprint of the test's inputs; lets the run cache skip the test while they are unchanged.</param>
    public BettererTest(
        string name,
        Func<T> test,
        BettererConstraint<T> constraint,
        IBettererSerializer<T>? serializer = null,
        Func<T, bool>? goal = null,
        DateTimeOffset? deadline = null,
        bool isSkipped = false,
        Func<string?>? fingerprint = null)
        : this(name, _ => Task.FromResult(test()), constraint, serializer, goal, deadline, isSkipped, fingerprint)
    {
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool IsSkipped { get; }

    /// <inheritdoc />
    /// <remarks>None once the deadline has passed: from then on the verdict no longer follows from the inputs alone.</remarks>
    public string? ComputeFingerprint() => _deadline < DateTimeOffset.UtcNow ? null : _fingerprint?.Invoke();

    /// <inheritdoc />
    public async Task<BettererRunSummary> RunAsync(
        JsonNode? baselineValue,
        BettererRunContext context,
        CancellationToken cancellationToken = default)
    {
        if (IsSkipped)
        {
            return BettererRunSummary.Skipped(Name);
        }

        T current;
        try
        {
            current = await _test(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            return BettererRunSummary.Failed(Name, error);
        }

        var serialized = _serializer.Serialize(current);
        var goalMet = _goal?.Invoke(current) ?? false;

        T baseline = default!;
        if (baselineValue is not null)
        {
            try
            {
                baseline = _serializer.Deserialize(baselineValue);
            }
            catch (Exception error) when (!context.Update)
            {
                return BettererRunSummary.Failed(Name, new InvalidDataException(
                    $"The recorded baseline of '{Name}' does not fit this test. If the test changed on purpose, " +
                    "replace it with --update (BETTERER_UPDATE=1 in a test framework).", error));
            }
            catch
            {
                baselineValue = null; // unreadable, and the caller asked to replace it
            }
        }

        var hasBaseline = baselineValue is not null;
        var comparison = hasBaseline ? _constraint(current, baseline) : BettererConstraintResult.Better;

        var deadlinePassed = _deadline is { } deadline && context.Now > deadline;

        BettererRunStatus status;
        bool shouldUpdate;

        // Meeting the goal does not excuse a regression: that is judged like any other result below.
        if (goalMet && comparison != BettererConstraintResult.Worse)
        {
            status = BettererRunStatus.Complete;
            shouldUpdate = comparison == BettererConstraintResult.Better; // see Same below
        }
        else if (deadlinePassed && !goalMet)
        {
            // The deadline lapsed without meeting the goal: the run fails, but progress is still kept.
            status = BettererRunStatus.Expired;
            shouldUpdate = comparison != BettererConstraintResult.Worse;
        }
        else if (!hasBaseline)
        {
            status = BettererRunStatus.New;
            shouldUpdate = true;
        }
        else
        {
            switch (comparison)
            {
                case BettererConstraintResult.Better:
                    status = BettererRunStatus.Better;
                    shouldUpdate = true;
                    break;

                case BettererConstraintResult.Same:
                    status = BettererRunStatus.Same;
                    // The result is unchanged, so the on-disk baseline is already correct; leaving
                    // it untouched keeps the results file diff-stable even if line numbers shifted.
                    shouldUpdate = false;
                    break;

                default:
                    if (context.Update)
                    {
                        status = BettererRunStatus.Updated;
                        shouldUpdate = true;
                    }
                    else
                    {
                        status = BettererRunStatus.Worse;
                        shouldUpdate = false;
                    }

                    break;
            }
        }

        return new BettererRunSummary
        {
            Name = Name,
            Status = status,
            Result = serialized,
            BaseDirectory = (current as BettererFileIssues)?.BaseDirectory,
            Baseline = baselineValue,
            ShouldUpdateResults = shouldUpdate,
            Deadline = _deadline,
        };
    }
}
