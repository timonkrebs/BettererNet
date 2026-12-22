using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BettererNet;

/// <summary>
/// A machine-local cache of per-test fingerprints. While a test's inputs, its baseline, and the
/// definition of the tests are unchanged, the runner skips it. This is a performance cache, not a
/// baseline — add <c>.betterer.cache</c> to <c>.gitignore</c> rather than committing it.
/// </summary>
public sealed class BettererCache
{
    /// <summary>The conventional cache file name.</summary>
    public const string DefaultFileName = ".betterer.cache";

    // Another version can find other issues in the same input, so its cache says nothing about this one.
    private static readonly string? CurrentVersion =
        typeof(BettererCache).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    private readonly SortedDictionary<string, string> _fingerprints;
    private readonly string? _definition;

    private BettererCache(string path, SortedDictionary<string, string> fingerprints, string? definition)
    {
        Path = path;
        _fingerprints = fingerprints;
        _definition = definition;
    }

    /// <summary>Path of the cache file on disk.</summary>
    public string Path { get; }

    /// <summary>Load the cache, returning an empty instance if there is no usable one yet.</summary>
    public static Task<BettererCache> LoadAsync(string path, CancellationToken cancellationToken = default) =>
        LoadAsync(path, definition: null, cancellationToken);

    /// <summary>Load the cache for one definition of the tests, returning an empty instance if there is no usable one yet.</summary>
    /// <param name="path">Path of the cache file.</param>
    /// <param name="definition">
    /// Identifies how the tests are defined, e.g. a hash of the config file. A cache written for another
    /// definition is ignored, because a fingerprint only covers a test's inputs, not its settings.
    /// </param>
    /// <param name="cancellationToken">Cancels loading.</param>
    public static async Task<BettererCache> LoadAsync(string path, string? definition, CancellationToken cancellationToken = default)
    {
        var fingerprints = new SortedDictionary<string, string>(StringComparer.Ordinal);

        if (File.Exists(path))
        {
            var text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            try
            {
                if (JsonNode.Parse(text) is JsonObject root
                    && root["version"]?.GetValue<string>() == CurrentVersion
                    && root["definition"]?.GetValue<string>() == definition
                    && root["fingerprints"] is JsonObject stored)
                {
                    foreach (var (name, node) in stored)
                    {
                        if (node is not null)
                        {
                            fingerprints[name] = node.GetValue<string>();
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
            {
                // It is only a cache: without a readable one every test runs, and it is written anew.
                fingerprints.Clear();
            }
        }

        return new BettererCache(path, fingerprints, definition);
    }

    /// <summary>Get the fingerprint cached for a test, if there is one.</summary>
    public bool TryGet(string name, out string? fingerprint)
    {
        if (_fingerprints.TryGetValue(name, out var value))
        {
            fingerprint = value;
            return true;
        }

        fingerprint = null;
        return false;
    }

    /// <summary>Store a test's fingerprint. Returns <c>true</c> if it changed.</summary>
    public bool Set(string name, string fingerprint)
    {
        if (_fingerprints.TryGetValue(name, out var existing) && existing == fingerprint)
        {
            return false;
        }

        _fingerprints[name] = fingerprint;
        return true;
    }

    /// <summary>Persist the cache to disk atomically.</summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var fingerprints = new JsonObject();
        foreach (var (name, fingerprint) in _fingerprints)
        {
            fingerprints[name] = fingerprint;
        }

        var root = new JsonObject { ["version"] = CurrentVersion, ["definition"] = _definition, ["fingerprints"] = fingerprints };
        var tempPath = Path + ".tmp";
        await File.WriteAllTextAsync(tempPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, Path, overwrite: true);
    }
}
