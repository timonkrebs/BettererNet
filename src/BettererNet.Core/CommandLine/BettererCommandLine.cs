namespace BettererNet;

/// <summary>The arguments of the command line. Parsing, checking and the help all go by the same two tables.</summary>
internal sealed class BettererCommandLine
{
    private const string RecordingCommands = "start precommit watch";
    private const string RunningCommands = $"ci {RecordingCommands}";
    private const string AllCommands = $"{RunningCommands} results merge init";

    private static readonly string[] Reporters = ["console", "github", "azure", "silent"];

    private static readonly (string Name, string Help)[] Commands =
    [
        ("start", "Run the tests and record progress. Fails if something got worse. This is the default."),
        ("ci", "Run the tests without recording. Also fails if the results file is out of date."),
        ("precommit", "Do the same as start, and add the results file to the commit. For a git hook."),
        ("watch", "Do the same as start, again after every change."),
        ("results", "Show what is recorded, without running a test."),
        ("merge", "Merge two versions of the results file into the first: merge [<base>] <ours> <theirs>"),
        ("init", "Create a betterer.json."),
    ];

    private static readonly Option[] Options =
    [
        new("--config", "-c", "<path>", $"{RunningCommands} results init", "The betterer.json. By default, the one in the current directory, or next to the script."),
        new("--results", "-r", "<path>", $"{RunningCommands} results init", "The results file. By default, the one that the betterer.json names, or .betterer.results next to it."),
        new("--filter", "-f", "<regex>", $"{RunningCommands} results", "Only take tests whose name matches, or does not match with a leading !. Repeatable."),
        new("--update", "-u", null, RecordingCommands, "Accept what got worse, record everything as it is now, and remove the results of tests that do not exist any more."),
        new("--strict", null, null, RecordingCommands, "Never accept what got worse, not even with --update."),
        new("--reporter", "-R", "<name>", RunningCommands, $"How to report: {string.Join(", ", Reporters)}. By default, console."),
        new("--sarif", null, "<path>", RunningCommands, "Also write the current issues to a SARIF report."),
        new("--markdown", null, "<path>", RunningCommands, "Also write a summary in Markdown."),
        new("--automerge", null, null, "init", "Let git merge the results file with this tool, instead of creating a betterer.json."),
        new("--help", "-h", null, AllCommands, "Show this help."),
        new("--version", null, null, AllCommands, "Show the version."),
    ];

    private readonly IReadOnlyList<string> _words;
    private readonly ILookup<string, string> _values;

    private BettererCommandLine(IReadOnlyList<string> words, ILookup<string, string> values)
    {
        _words = words;
        _values = values;
    }

    public string Command => _words.FirstOrDefault("start");

    /// <summary>The files to merge.</summary>
    public IEnumerable<string> Files => _words.Skip(1);

    public string? Config => _values["--config"].LastOrDefault();

    public string? Results => _values["--results"].LastOrDefault();

    public IReadOnlyList<string> Filters => [.. _values["--filter"]];

    public bool Update => _values.Contains("--update") && !_values.Contains("--strict");

    public string Reporter => _values["--reporter"].LastOrDefault("console").ToLowerInvariant();

    public string? Sarif => _values["--sarif"].LastOrDefault();

    public string? Markdown => _values["--markdown"].LastOrDefault();

    public bool Automerge => _values.Contains("--automerge");

    public bool IsHelp => _values.Contains("--help");

    public bool IsVersion => _values.Contains("--version");

    /// <exception cref="ArgumentException">The arguments are wrong.</exception>
    public static BettererCommandLine Parse(IReadOnlyList<string> args)
    {
        var words = new List<string>();
        var values = new List<(Option Option, string Value)>();
        for (var index = 0; index < args.Count; index++)
        {
            if (!args[index].StartsWith('-'))
            {
                words.Add(args[index]);
                continue;
            }

            var parts = args[index].Split('=', 2);
            var option = Array.Find(Options, option => parts[0] == option.Name || parts[0] == option.Short)
                ?? throw new ArgumentException($"Unknown option '{parts[0]}'. See --help.");
            if (option.Value is null)
            {
                values.Add(parts.Length == 1 ? (option, string.Empty) : throw new ArgumentException($"{option.Name} takes no value."));
                continue;
            }

            // An empty value usually comes from a variable that is not set.
            var value = parts.Length > 1 ? parts[1] : args.ElementAtOrDefault(++index);
            values.Add(!string.IsNullOrEmpty(value) ? (option, value) : throw new ArgumentException($"Missing value for {option.Name}."));
        }

        var line = new BettererCommandLine(words, values.ToLookup(value => value.Option.Name, value => value.Value));
        if (!Commands.Any(known => known.Name == line.Command))
        {
            throw new ArgumentException($"Unknown command '{line.Command}'. Expected: {string.Join(", ", Commands.Select(known => known.Name))}.");
        }

        if (values.Find(value => !value.Option.IsFor(line.Command)).Option is { } misplaced)
        {
            throw new ArgumentException($"The command {line.Command} has no option {misplaced.Name}.");
        }

        if (line is { IsHelp: false, IsVersion: false } && (line.Command == "merge" ? line.Files.Count() is not (2 or 3) : line.Files.Any()))
        {
            throw new ArgumentException(line.Command == "merge" ? "Usage: merge [<base>] <ours> <theirs>" : $"Unexpected argument '{line.Files.First()}'.");
        }

        return Reporters.Contains(line.Reporter)
            ? line
            : throw new ArgumentException($"Unknown reporter '{line.Reporter}'. Expected: {string.Join(", ", Reporters)}.");
    }

    /// <summary>The commands and their options, or only the options of a command if one is given.</summary>
    /// <param name="program">How to start this program.</param>
    public string GetHelp(string program)
    {
        var command = Array.Find(Commands, command => command.Name == _words.FirstOrDefault());
        var options = Options.Where(option => command.Name is null || option.IsFor(command.Name))
            .Select(option => ($"{(option.Short is null ? "   " : $"{option.Short},")} {option.Name} {option.Value}", option.Help));
        return command.Name is null
            ? $"Usage: {program} [command] [options]\n\nCommands:\n{Align(Commands)}\n\nOptions:\n{Align(options)}"
            : $"Usage: {program} {command.Name} [options]\n\n{command.Help}\n\nOptions:\n{Align(options)}";

        static string Align(IEnumerable<(string Name, string Help)> rows) => string.Join('\n', rows.Select(row => $"  {row.Name,-24}  {row.Help}"));
    }

    /// <param name="Name">The name of the option.</param>
    /// <param name="Short">The short form of the name, if there is one.</param>
    /// <param name="Value">What the value stands for, or <c>null</c> if the option takes none.</param>
    /// <param name="CommandNames">The commands that have this option.</param>
    /// <param name="Help">What the option does.</param>
    private sealed record Option(string Name, string? Short, string? Value, string CommandNames, string Help)
    {
        public bool IsFor(string command) => CommandNames.Split(' ').Contains(command);
    }
}
