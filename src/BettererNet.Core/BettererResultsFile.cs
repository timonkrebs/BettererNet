using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>
/// Reads and writes the results file: what each test found last, under the name of the test. The file is committed, so the
/// same results always give the same text, and every issue has its own line, for diffs and merges.
/// </summary>
internal static partial class BettererResultsFile
{
    public const string DefaultFileName = ".betterer.results";

    // In quotes, because version 0.4 and older ones do not check the number. They would overwrite what they cannot read.
    private const string Version = "3";

    // People read the file, so umlauts and quotes in a message stay readable.
    private static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = Encoder };

    /// <summary>Read the results by the names of their tests. Without a file there are none.</summary>
    /// <exception cref="InvalidDataException">The file is damaged, or comes from a newer version.</exception>
    public static SortedDictionary<string, BettererResult> Read(string path)
    {
        var text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        try
        {
            return string.IsNullOrWhiteSpace(text) ? new(StringComparer.Ordinal) : Parse(text);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException(text.Contains("<<<<<<<", StringComparison.Ordinal)
                ? $"'{path}' contains conflict markers. BettererNet can merge both versions: run its command `init --automerge`, " +
                    "and then `git checkout -m` for this file."
                : $"'{path}' is not a valid results file: {error.Message}", error);
        }
    }

    /// <summary>Write the results.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="results">The results by the names of their tests.</param>
    public static void Write(string path, IReadOnlyDictionary<string, BettererResult> results)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // A run that is stopped in between must not leave half a file.
        var temporary = $"{path}.tmp";
        try
        {
            File.WriteAllText(temporary, Format(results));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // On Windows, the message of .NET does not say which file is read-only or in use.
            throw new IOException($"Cannot write '{path}': {error.Message}", error);
        }
        finally
        {
            File.Delete(temporary); // is still there if the path is a directory, for example
        }
    }

    private static SortedDictionary<string, BettererResult> Parse(string text)
    {
        var root = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("Expected a JSON object.");
        var version = root["version"]?.ToString();
        if (version is not ("2" or Version))
        {
            throw new JsonException($"Its version is {version ?? "missing"}, but this version of BettererNet reads 2 and {Version}.");
        }

        var results = new SortedDictionary<string, BettererResult>(StringComparer.Ordinal);
        foreach (var (name, result) in root["results"] as JsonObject ?? [])
        {
            results[name] = result switch
            {
                JsonValue number when number.TryGetValue(out double value) => new BettererNumber(value),
                JsonArray names when names.All(IsText) => new BettererIssues(names.Select(name => new BettererIssue(name!.GetValue<string>()))),
                JsonObject files when files.All(file => file.Value is JsonArray issues && issues.All(IsIssue)) =>
                    new BettererIssues(files.SelectMany(file => file.Value!.AsArray(), (file, issue) => ReadIssue(file.Key, issue!, version))),
                _ => new UnknownResult(result?.ToJsonString(JsonOptions) ?? "null"),
            };
        }

        return results;

        static bool IsText(JsonNode? value) => value?.GetValueKind() == JsonValueKind.String;

        static bool IsNumber(JsonNode? value) => value is JsonValue number && number.TryGetValue(out int _);

        static bool IsIssue(JsonNode? issue) => issue is JsonObject json
            && IsText(json["message"])
            && (json["rule"] is not { } rule || IsText(rule))
            && (json["line"] is not { } line || IsNumber(line))
            && (json["column"] is not { } column || IsNumber(column));
    }

    private static BettererIssue ReadIssue(string file, JsonNode issue, string version)
    {
        var message = issue["message"]!.GetValue<string>();
        var rule = issue["rule"]?.GetValue<string>();
        if (version == "2" && RuleInMessage().Match(message) is { Success: true } match)
        {
            (rule, message) = (match.Groups["rule"].Value, message[match.Length..]);
        }

        return new BettererIssue(message)
        {
            File = file.Length == 0 ? null : file,
            Line = issue["line"]?.GetValue<int>() ?? 0,
            Column = issue["column"]?.GetValue<int>() ?? 0,
            Rule = rule,
        };
    }

    // The JSON writer puts either everything on its own line or nothing.
    private static string Format(IReadOnlyDictionary<string, BettererResult> results)
    {
        var entries = results.Select(result => $"{Quote(result.Key)}: {FormatResult(result.Value)}");
        return $"{{\n  \"version\": \"{Version}\",\n  \"results\": {Lines("  ", '{', entries, '}')}\n}}\n";

        static string FormatResult(BettererResult result) =>
            result is not BettererIssues { All: var issues } ? result.ToString()!
            : issues.All(issue => issue is { File: null, Line: 0, Column: 0, Rule: null })
                ? Lines("    ", '[', issues.Select(issue => Quote(issue.Message)), ']')
            : Lines("    ", '{', issues.GroupBy(issue => issue.File).Select(FormatFile), '}');

        static string FormatFile(IGrouping<string?, BettererIssue> file) =>
            $"{Quote(file.Key ?? string.Empty)}: {Lines("      ", '[', file.Select(FormatIssue), ']')}";

        static string FormatIssue(BettererIssue issue)
        {
            var line = issue.Line == 0 ? string.Empty : $"\"line\": {issue.Line}, ";
            var column = issue.Column == 0 ? string.Empty : $"\"column\": {issue.Column}, ";
            var rule = issue.Rule is null ? string.Empty : $"\"rule\": {Quote(issue.Rule)}, ";
            return $"{{ {line}{column}{rule}\"message\": {Quote(issue.Message)} }}";
        }

        static string Lines(string indentation, char start, IEnumerable<string> items, char end)
        {
            var lines = string.Join(",", items.Select(item => $"\n{indentation}  {item}"));
            return lines.Length == 0 ? $"{start}{end}" : $"{start}{lines}\n{indentation}{end}";
        }

        static string Quote(string text) => $"\"{JsonEncodedText.Encode(text, Encoder)}\"";
    }

    // Version 2 had the rule in the message, such as "CS8602: Dereference of a possibly null reference." Some findings of
    // `dotnet format` had it twice, and the level: "IDE0040: warning IDE0040: Accessibility modifiers required".
    [GeneratedRegex(@"^(?<rule>[A-Za-z]+\d+): ((hidden|info|warning|error) \k<rule>: )?")]
    private static partial Regex RuleInMessage();

    /// <summary>
    /// A result of a kind that does not exist any more. Until its test replaces it, it stays in the file as it is.
    /// </summary>
    private sealed class UnknownResult(string json) : BettererResult
    {
        internal override double Size => 0;

        public override string ToString() => json;
    }
}
