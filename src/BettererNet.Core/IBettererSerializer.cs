using System.Text.Json;
using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>Converts a test's result value to and from the JSON stored in the results file.</summary>
public interface IBettererSerializer<T>
{
    /// <summary>Convert a result to the JSON stored in the results file.</summary>
    JsonNode? Serialize(T value);

    /// <summary>Rebuild a result from the JSON stored in the results file.</summary>
    T Deserialize(JsonNode? value);
}

/// <summary>Default <see cref="IBettererSerializer{T}"/> backed by <c>System.Text.Json</c>.</summary>
public sealed class JsonBettererSerializer<T> : IBettererSerializer<T>
{
    /// <summary>Shared, stateless instance.</summary>
    public static readonly JsonBettererSerializer<T> Instance = new();

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.General);

    /// <inheritdoc />
    public JsonNode? Serialize(T value) => JsonSerializer.SerializeToNode(value, Options);

    /// <inheritdoc />
    public T Deserialize(JsonNode? value) =>
        value is null
            ? throw new InvalidOperationException("Cannot deserialize a null result value.")
            : value.Deserialize<T>(Options)!;
}
