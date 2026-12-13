using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>One recorded point in a test suite's history: per-test issue/value counts at an instant.</summary>
public sealed record BettererHistorySnapshot
{
    /// <summary>When the snapshot was taken.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>The issue/value count of each test at that instant, keyed by test name.</summary>
    public required IReadOnlyDictionary<string, long> Counts { get; init; }
}

/// <summary>
/// An append-only history of suite snapshots, used to show the trend (debt burning down) over time
/// and render a markdown report.
/// </summary>
public sealed class BettererHistory
{
    /// <summary>The conventional history file name.</summary>
    public const string DefaultFileName = ".betterer.history.json";

    private const int CurrentVersion = 1;

    private readonly List<BettererHistorySnapshot> _snapshots;

    private BettererHistory(string path, List<BettererHistorySnapshot> snapshots)
    {
        Path = path;
        _snapshots = snapshots;
    }

    /// <summary>Path of the history file on disk.</summary>
    public string Path { get; }

    /// <summary>The recorded snapshots, in the order they were appended.</summary>
    public IReadOnlyList<BettererHistorySnapshot> Snapshots => _snapshots;

    /// <summary>Load the history, returning an empty instance if the file does not yet exist.</summary>
    public static async Task<BettererHistory> LoadAsync(string path, CancellationToken cancellationToken = default) =>
        new(path, File.Exists(path)
            ? Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false))
            : new List<BettererHistorySnapshot>());

    /// <summary>
    /// Synchronous counterpart of <see cref="LoadAsync"/>, for callers that cannot await — such as an
    /// <see cref="IBettererReporter"/> — so they do not have to block on a task.
    /// </summary>
    public static BettererHistory Load(string path) =>
        new(path, File.Exists(path) ? Parse(File.ReadAllText(path)) : new List<BettererHistorySnapshot>());

    /// <summary>Add a snapshot to the end of the history. Call a save method to persist it.</summary>
    public void Append(BettererHistorySnapshot snapshot) => _snapshots.Add(snapshot);

    /// <summary>Persist the history to disk atomically.</summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        var tempPath = PrepareTempPath();
        await File.WriteAllTextAsync(tempPath, Serialize(), cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, Path, overwrite: true);
    }

    /// <summary>Synchronous counterpart of <see cref="SaveAsync"/>.</summary>
    public void Save()
    {
        var tempPath = PrepareTempPath();
        File.WriteAllText(tempPath, Serialize());
        File.Move(tempPath, Path, overwrite: true);
    }

    /// <summary>Render the most recent snapshots as a markdown trend table (one row per run).</summary>
    public string RenderMarkdown(int maxRows = 20)
    {
        var builder = new StringBuilder();
        builder.AppendLine("## Betterer trend");
        builder.AppendLine();

        var tests = _snapshots.SelectMany(snapshot => snapshot.Counts.Keys).Distinct().OrderBy(name => name, StringComparer.Ordinal).ToList();
        var rows = _snapshots.TakeLast(maxRows).ToList();
        if (tests.Count == 0 || rows.Count == 0)
        {
            builder.AppendLine("_No history yet._");
            return builder.ToString();
        }

        builder.Append("| When |");
        foreach (var test in tests)
        {
            builder.Append(' ').Append(test).Append(" |");
        }

        builder.AppendLine();
        builder.Append("| --- |");
        foreach (var _ in tests)
        {
            builder.Append(" --- |");
        }

        builder.AppendLine();
        foreach (var snapshot in rows)
        {
            builder.Append("| ").Append(snapshot.Timestamp.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(" |");
            foreach (var test in tests)
            {
                builder.Append(' ').Append(snapshot.Counts.TryGetValue(test, out var value) ? value.ToString(CultureInfo.InvariantCulture) : "-").Append(" |");
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static List<BettererHistorySnapshot> Parse(string json)
    {
        var snapshots = new List<BettererHistorySnapshot>();

        if (JsonNode.Parse(json) is JsonObject root && root["snapshots"] is JsonArray array)
        {
            foreach (var node in array.OfType<JsonObject>())
            {
                var timestamp = node["timestamp"] is JsonValue timeValue && timeValue.TryGetValue<DateTimeOffset>(out var parsed)
                    ? parsed
                    : default;

                var counts = new Dictionary<string, long>(StringComparer.Ordinal);
                if (node["counts"] is JsonObject countsObject)
                {
                    foreach (var (name, value) in countsObject)
                    {
                        if (value is JsonValue countValue && countValue.TryGetValue<long>(out var count))
                        {
                            counts[name] = count;
                        }
                    }
                }

                snapshots.Add(new BettererHistorySnapshot { Timestamp = timestamp, Counts = counts });
            }
        }

        return snapshots;
    }

    private string Serialize()
    {
        var array = new JsonArray();
        foreach (var snapshot in _snapshots)
        {
            var counts = new JsonObject();
            foreach (var (name, value) in snapshot.Counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                counts[name] = value;
            }

            array.Add(new JsonObject { ["timestamp"] = snapshot.Timestamp, ["counts"] = counts });
        }

        var root = new JsonObject { ["version"] = CurrentVersion, ["snapshots"] = array };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    // Makes sure the target directory exists and returns the temporary path the content is written
    // to before being moved into place, so a reader never sees a half-written history file.
    private string PrepareTempPath()
    {
        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return Path + ".tmp";
    }
}
