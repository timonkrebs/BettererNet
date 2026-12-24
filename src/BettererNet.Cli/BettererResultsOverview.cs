using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BettererNet.Cli;

/// <summary>Sums up the recorded issues of a test: which are the most frequent, and where most of them are.</summary>
internal static partial class BettererResultsOverview
{
    private const int MaxLines = 10;
    private const int MaxMessageLength = 100;

    public static void Write(TextWriter output, JsonNode result)
    {
        if (result is JsonObject files)
        {
            var issues = files
                .SelectMany(file => file.Value as JsonArray ?? [], (file, issue) => (File: file.Key, Message: MessageOf(issue)))
                .ToList();
            WriteRules(output, issues.Select(issue => issue.Message).OfType<string>());
            WritePlaces(output, issues.Select(issue => issue.File), '/');
        }
        else if (result is JsonArray types && types.All(type => type?.GetValueKind() == JsonValueKind.String))
        {
            // The types that break an architecture rule. Their folders are the namespaces.
            WritePlaces(output, types.Select(type => type!.GetValue<string>()), '.');
        }
    }

    // Custom tests may record anything, so this expects nothing.
    private static string? MessageOf(JsonNode? issue) =>
        (issue is JsonObject ? issue["message"] : issue) is JsonValue value && value.TryGetValue(out string? message) ? message : null;

    // "CS8602: Dereference of ..." belongs to the rule CS8602. A message without a rule, such as what a pattern
    // matched, stands for itself, unless it is empty. A rule is listed with its message if that is always the same.
    private static void WriteRules(TextWriter output, IEnumerable<string> messages)
    {
        var rules = messages
            .Select(message => message.Split('\n')[0].TrimEnd())
            .Where(message => message.Length > 0)
            .GroupBy(message => Rule().Match(message) is { Success: true } rule ? rule.Value : message)
            .Select(group => (Count: group.Count(), Text: group.Distinct().Count() == 1 ? group.First() : group.Key))
            .OrderByDescending(rule => rule.Count).ThenBy(rule => rule.Text, StringComparer.Ordinal)
            .Select(rule => rule.Text.Length <= MaxMessageLength ? rule : rule with { Text = $"{rule.Text[..MaxMessageLength]}..." })
            .ToList();

        WriteLines(output, "Most frequent", [.. rules.Take(MaxLines)], omitted: rules.Count - MaxLines);
    }

    // A tree of the places with the most issues, in which a folder counts everything below it.
    private static void WritePlaces(TextWriter output, IEnumerable<string> files, char separator)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            for (var place = file; place.Length > 0; place = ParentOf(place))
            {
                counts[place] = counts.GetValueOrDefault(place) + 1;
            }
        }

        // Leave out a folder if all of its issues are in a single subfolder or file.
        foreach (var (place, count) in counts.ToList())
        {
            if (counts.GetValueOrDefault(ParentOf(place)) == count)
            {
                counts.Remove(ParentOf(place));
            }
        }

        // The other folders have more issues than anything in them, so no place is listed without its folder.
        var top = counts
            .OrderByDescending(place => place.Value).ThenBy(place => place.Key, StringComparer.Ordinal)
            .Take(MaxLines)
            .ToList();

        var lines = new List<(int Count, string Text)>();
        AddContentsOf(folder: string.Empty, indent: string.Empty);
        WriteLines(output, "Most affected", lines, omitted: counts.Count - MaxLines);

        void AddContentsOf(string folder, string indent)
        {
            foreach (var (place, count) in top.Where(place => ListedParentOf(place.Key) == folder))
            {
                lines.Add((count, indent + (folder.Length == 0 ? place : place[(folder.Length + 1)..])));
                AddContentsOf(place, indent + "  ");
            }
        }

        string ListedParentOf(string place)
        {
            var parent = ParentOf(place);
            return parent.Length == 0 || counts.ContainsKey(parent) ? parent : ListedParentOf(parent);
        }

        string ParentOf(string place) => place.LastIndexOf(separator) is > 0 and var end ? place[..end] : string.Empty;
    }

    private static void WriteLines(TextWriter output, string title, List<(int Count, string Text)> lines, int omitted)
    {
        if (lines.Count == 0)
        {
            return;
        }

        output.WriteLine($"      {title}:");
        var width = lines.Max(line => line.Count).ToString().Length;
        foreach (var (count, text) in lines)
        {
            output.WriteLine($"        {count.ToString().PadLeft(width)}  {text}");
        }

        if (omitted > 0)
        {
            output.WriteLine($"        ... and {omitted} more");
        }
    }

    [GeneratedRegex(@"^\S+(?=: )")]
    private static partial Regex Rule();
}
