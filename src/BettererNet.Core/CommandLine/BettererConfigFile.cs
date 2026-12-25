using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>
/// Reads a <c>betterer.json</c>, which defines tests without any code. <c>betterer.schema.json</c> describes the format for
/// editors, so keep it in step with this class.
/// </summary>
internal static class BettererConfigFile
{
    /// <summary>Read the tests and the path of the results file.</summary>
    /// <param name="path">The full path of the configuration. The paths in it start in its directory.</param>
    /// <exception cref="InvalidDataException">The configuration is not valid.</exception>
    public static (IReadOnlyList<BettererTest> Tests, string ResultsPath) Load(string path)
    {
        if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "Compiled configurations are gone. Define the tests in a script instead: https://github.com/timonkrebs/BettererNet/blob/main/DOCUMENTATION.md#scripts");
        }

        try
        {
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, AllowDuplicateProperties = false };
            var config = new Section(JsonNode.Parse(File.ReadAllText(path), documentOptions: options));
            config.Node("$schema"); // only for editors
            var results = Path.GetFullPath(config.Text("results") ?? BettererResultsFile.DefaultFileName, Path.GetDirectoryName(path)!);
            var tests = config.Object("tests").Select(test => ReadTest(test.Key, test.Value)).ToList();
            config.RejectUnknownKeys();
            return (tests, results);
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            throw new InvalidDataException($"'{path}' is not valid. {error.Message}", error);
        }
    }

    private static BettererTest ReadTest(string name, JsonNode? json)
    {
        try
        {
            var test = new Section(json);
            var result = test.Required("type").ToLowerInvariant() switch
            {
                "regex" => BettererRegexTest.Create(
                    name,
                    ReadPattern(test),
                    test.List("includes") ?? ["**/*.cs"],
                    test.List("excludes"),
                    test.Text("directory"),
                    test.Flag("ignoreCase") ? RegexOptions.IgnoreCase : RegexOptions.None),
                "build" => BettererBuildTest.Create(name, test.Text("project") ?? ".", test.List("diagnostics"), test.Text("configuration")),
                "coverage" => BettererCoverageTest.Create(name, test.Required("report")),
                "sarif" => BettererSarifTest.Create(name, test.Required("report"), test.List("levels")),
                "format" => BettererFormatTest.Create(name, test.Required("report"), test.List("diagnostics")),
                var type => throw new FormatException($"'{type}' is not a type of test. Expected: regex, build, coverage, sarif, format."),
            };

            result = result with
            {
                Goal = test.Number("goal"),
                Deadline = test.Date("deadline"),
                Budget = test.Number("budget"),
                Owner = test.Text("owner"),
                IsSkipped = test.Flag("skip"),
            };
            test.RejectUnknownKeys();
            return result;
        }
        catch (Exception error) when (error is FormatException or ArgumentException or InvalidOperationException)
        {
            // An argument can be wrong, too, such as a pattern that is no regular expression.
            throw new FormatException($"Test '{name}': {error.Message}", error);
        }
    }

    // No file contains a backspace, so such a pattern would find nothing, which passes for a perfect result.
    private static string ReadPattern(Section test) => test.Required("pattern") is var pattern && !pattern.Contains('\b')
        ? pattern
        : throw new FormatException(@"'pattern' contains \b, which is a backspace in JSON. Write \\b for the start or the end of a word.");

    // An object in the configuration. It remembers which keys were read, so that a key that nothing reads, usually a typo, can
    // be reported instead of silently changing what is checked.
    private sealed class Section(JsonNode? node)
    {
        private readonly List<string> _known = [];
        private readonly JsonObject _json = node as JsonObject ?? throw new FormatException("Expected an object.");

        public JsonNode? Node(string key)
        {
            _known.Add(key);
            return _json[key];
        }

        public string? Text(string key) =>
            Read<string>(key, "a string") is not "" and var text ? text : throw WrongType(key, "a string that is not empty");

        public string Required(string key) => Text(key) ?? throw new FormatException($"'{key}' is missing.");

        public bool Flag(string key) => Read<bool?>(key, "true or false") ?? false;

        public int? Number(string key) =>
            Read<int?>(key, "a whole number") is not < 0 and var number ? number : throw WrongType(key, "a whole number that is not negative");

        public DateOnly? Date(string key) =>
            Text(key) is not { } text ? null
            : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
            : throw WrongType(key, "a date such as 2027-06-30");

        public IReadOnlyList<string>? List(string key) => Node(key) switch
        {
            null => null,
            JsonArray array when array.All(item => item?.GetValueKind() == JsonValueKind.String) => [.. array.Select(item => item!.GetValue<string>())],
            _ => throw WrongType(key, "a list of strings"),
        };

        public JsonObject Object(string key) => Node(key) switch
        {
            null => [],
            JsonObject json => json,
            _ => throw WrongType(key, "an object"),
        };

        public void RejectUnknownKeys()
        {
            if (_json.Select(pair => pair.Key).Except(_known).FirstOrDefault() is { } unknown)
            {
                throw new FormatException($"The key '{unknown}' is unknown. Expected: {string.Join(", ", _known)}.");
            }
        }

        private T? Read<T>(string key, string expected) =>
            Node(key) is not { } node ? default
            : node is JsonValue value && value.TryGetValue<T>(out var result) ? result
            : throw WrongType(key, expected);

        private static FormatException WrongType(string key, string expected) => new($"'{key}' must be {expected}.");
    }
}
