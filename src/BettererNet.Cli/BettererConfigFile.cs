using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BettererNet.Cli;

/// <summary>
/// Loads a declarative <c>betterer.json</c> so the built-in data-driven tests (regex, build, coverage,
/// SARIF, dotnet-format) can run without compiling a C# config assembly. Relative paths resolve against
/// the file's directory. Tests needing code (Roslyn syntax queries, NetArchTest rules) use a compiled config.
/// Unknown keys and values of the wrong type are errors; <c>betterer.schema.json</c> describes the
/// format for editors, so keep it in step with this class.
/// </summary>
public static class BettererConfigFile
{
    // Regex tests glob the repo, so skip generated build output by default; an explicit "excludes"
    // overrides this.
    private static readonly string[] DefaultExcludes = ["**/bin/**", "**/obj/**"];

    /// <summary>Whether <paramref name="path"/> looks like a declarative config rather than an assembly.</summary>
    public static bool IsConfigFile(string path) =>
        path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase);

    /// <summary>Parse the config into tests and the results-file path, which defaults to <c>.betterer.results</c> beside it.</summary>
    /// <exception cref="InvalidOperationException">The config is not valid.</exception>
    public static (IReadOnlyList<IBettererTest> Tests, string ResultsPath) Load(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var baseDirectory = Path.GetDirectoryName(fullPath) ?? Directory.GetCurrentDirectory();

        // Tolerate comments and trailing commas so `.json` and `.jsonc` both parse.
        var documentOptions = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            AllowDuplicateProperties = false,
        };

        if (JsonNode.Parse(File.ReadAllText(fullPath), documentOptions: documentOptions) is not JsonObject root)
        {
            throw new InvalidOperationException($"'{path}' is not a JSON object.");
        }

        var config = new Section(root, $"'{path}'");
        config.Node("$schema"); // for editors only
        var results = ResolvePath(config.Text("results") is { Length: > 0 } file ? file : BettererResultsFile.DefaultFileName, baseDirectory);

        var tests = new List<IBettererTest>();
        if (config.Node("tests") is { } testsNode)
        {
            if (testsNode is not JsonObject testsObject)
            {
                throw new InvalidOperationException("'tests' must be a JSON object of name -> test.");
            }

            foreach (var (name, node) in testsObject)
            {
                if (node is not JsonObject spec)
                {
                    throw new InvalidOperationException($"Test '{name}' must be a JSON object.");
                }

                tests.Add(Build(name, new Section(spec, $"Test '{name}'"), baseDirectory));
            }
        }

        config.RejectUnknownKeys();
        return (tests, results);
    }

    private static IBettererTest Build(string name, Section spec, string baseDirectory)
    {
        var type = spec.Required("type").ToLowerInvariant();
        var goal = spec.Flag("goalZero") ? BettererFileTest.NoIssues : null;

        IBettererTest test = type switch
        {
            "regex" => BettererRegexTest.Create(
                name,
                spec.Required("pattern"),
                spec.List("includes") ?? ["**/*.cs"],
                excludes: spec.List("excludes") ?? DefaultExcludes,
                baseDirectory: spec.Text("baseDirectory") is { Length: > 0 } directory ? ResolvePath(directory, baseDirectory) : baseDirectory,
                options: spec.Flag("ignoreCase") ? RegexOptions.IgnoreCase : RegexOptions.None,
                goal: goal),

            "build" => BettererBuildTest.Create(
                name,
                ResolvePath(spec.Text("project") ?? ".", baseDirectory),
                diagnostics: spec.List("diagnostics"),
                configuration: spec.Text("configuration"),
                goal: goal,
                baseDirectory: baseDirectory),

            "coverage" => BettererCoverageTest.Create(
                name,
                ResolvePath(spec.Required("report"), baseDirectory),
                goal: goal,
                baseDirectory: baseDirectory),

            "sarif" => BettererSarifTest.Create(
                name,
                ResolvePath(spec.Required("report"), baseDirectory),
                levels: spec.List("levels")?.ToHashSet(StringComparer.OrdinalIgnoreCase),
                goal: goal,
                baseDirectory: baseDirectory),

            "format" => BettererFormatTest.Create(
                name,
                ResolvePath(spec.Required("report"), baseDirectory),
                diagnostics: spec.List("diagnostics")?.ToHashSet(StringComparer.OrdinalIgnoreCase),
                goal: goal,
                baseDirectory: baseDirectory),

            _ => throw new InvalidOperationException(
                $"Test '{name}' has unknown type '{type}'. Supported declarative types: regex, build, coverage, sarif, format."),
        };

        // Optional large-team triage metadata: an owner to route debt to, and a hard issue ceiling.
        test = test.WithOwnership(spec.Text("owner"), spec.Number("budget"));

        spec.RejectUnknownKeys();
        return test;
    }

    private static string ResolvePath(string path, string baseDirectory) =>
        Path.IsPathRooted(path) ? path : Path.Combine(baseDirectory, path);

    // One JSON object of the config. It remembers which keys were read, so that a key nothing reads, usually
    // a typo, can be reported instead of silently changing what is checked.
    private sealed class Section(JsonObject json, string name)
    {
        private readonly List<string> _known = [];

        public JsonNode? Node(string key)
        {
            _known.Add(key);
            return json[key];
        }

        public string? Text(string key) => Read<string>(key, "a string");

        public string Required(string key) =>
            Text(key) ?? throw new InvalidOperationException($"{name} is missing '{key}'.");

        public bool Flag(string key) => Read<bool?>(key, "true or false") ?? false;

        public int? Number(string key) => Read<int?>(key, "an integer");

        public IReadOnlyList<string>? List(string key) => Node(key) switch
        {
            null => null,
            JsonArray array when array.All(item => item?.GetValueKind() == JsonValueKind.String) => array.Select(item => item!.GetValue<string>()).ToList(),
            _ => throw WrongType(key, "a list of strings"),
        };

        public void RejectUnknownKeys()
        {
            if (json.FirstOrDefault(pair => !_known.Contains(pair.Key)).Key is { } unknown)
            {
                throw new InvalidOperationException($"{name}: unknown key '{unknown}'. Expected: {string.Join(", ", _known)}.");
            }
        }

        private T? Read<T>(string key, string expected) =>
            Node(key) is not { } node ? default
            : node is JsonValue value && value.TryGetValue<T>(out var result) ? result
            : throw WrongType(key, expected);

        private InvalidOperationException WrongType(string key, string expected) => new($"{name}: '{key}' must be {expected}.");
    }
}
