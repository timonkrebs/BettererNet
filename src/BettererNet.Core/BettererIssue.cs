using System.Text;

namespace BettererNet;

/// <summary>Something that a test found, such as a warning in a file, or the name of a type that breaks a rule.</summary>
/// <param name="Message">What it is. A later run recognizes the issue by this, its file and its rule.</param>
public sealed record BettererIssue(string Message)
{
    // From the mildest to the most severe.
    private static readonly string[] Levels = ["none", "note", "warning", "error"];

    /// <summary>What it is. A later run recognizes the issue by this, its file and its rule.</summary>
    public string Message { get; init => field = MakeRecordable(value); } = MakeRecordable(Message);

    /// <summary>
    /// The file it is in, if it is in one. A relative path starts at <see cref="BettererRunContext.BaseDirectory"/>.
    /// </summary>
    public string? File { get; init; }

    /// <summary>The line, starting at 1, or 0 if it is unknown.</summary>
    public int Line { get; init; }

    /// <summary>The column, starting at 1, or 0 if it is unknown.</summary>
    public int Column { get; init; }

    /// <summary>
    /// The rule it breaks, such as <c>CS8602</c>, if there is one. The issue then stays the same if a number in its message
    /// gets better.
    /// </summary>
    public string? Rule { get; init; }

    /// <summary>
    /// How severe it is for tools that read the SARIF export: <c>none</c>, <c>note</c>, <c>warning</c> or <c>error</c>.
    /// </summary>
    /// <exception cref="ArgumentException">There is no such level.</exception>
    public string Level { get; init => field = CheckLevel(value); } = "warning";

    /// <summary>What the issue says. Its position is no part of that, because other changes to the file move it.</summary>
    internal string Text => Rule is null ? Message : $"{Rule}: {Message}";

    /// <summary>The bigger, the more severe is the <see cref="Level"/>.</summary>
    internal int Severity => Array.IndexOf(Levels, Level);

    /// <summary>The issue in one line, such as <c>src/Order.cs:14:20 CS8602: Dereference of a possibly null reference.</c></summary>
    public override string ToString() => (File, Line, Column) switch
    {
        (null, _, _) => Text,
        (_, 0, _) => $"{File} {Text}",
        (_, _, 0) => $"{File}:{Line} {Text}",
        _ => $"{File}:{Line}:{Column} {Text}",
    };

    internal static string CheckLevel(string level) =>
        Array.Find(Levels, known => known.Equals(level, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"'{level}' is not a level. Expected: {string.Join(", ", Levels)}.");

    // A pattern can match half an emoji, which no file can hold, or only spaces, which nobody can see.
    private static string MakeRecordable(string text) =>
        string.IsNullOrWhiteSpace(text) ? "(blank)" : Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));
}
