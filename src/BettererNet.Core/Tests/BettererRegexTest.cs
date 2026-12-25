using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>Finds a pattern in files, for example to ban an API step by step, or to work off TODOs.</summary>
public static partial class BettererRegexTest
{
    private const int MaxLength = 80;

    // A pattern that backtracks too much on some file must not hang the run.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>Create a test in which every match of a regular expression is an issue.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="pattern">
    /// The regular expression. <c>^</c> and <c>$</c> stand for the start and the end of a file, or of each line with
    /// <see cref="RegexOptions.Multiline"/>. CRLF counts as LF, unless the pattern asks for a carriage return, for example with
    /// <c>\r</c>.
    /// </param>
    /// <param name="includes">Globs of the files to search, such as <c>**/*.cs</c>.</param>
    /// <param name="excludes">Globs of the files to leave out, besides everything in <c>bin</c> and <c>obj</c>.</param>
    /// <param name="directory">
    /// The directory to search, in which the globs start. Defaults to <see cref="BettererRunContext.BaseDirectory"/>.
    /// </param>
    /// <param name="options">Options for the regular expression, such as <see cref="RegexOptions.IgnoreCase"/>.</param>
    public static BettererTest Create(
        string name,
        string pattern,
        IEnumerable<string> includes,
        IEnumerable<string>? excludes = null,
        string? directory = null,
        RegexOptions options = RegexOptions.None)
    {
        if (!includes.Any())
        {
            throw new ArgumentException("The list of includes is empty.");
        }

        // Upper and lower case do not belong together in the same way in all languages, but the results are shared.
        var regex = new Regex(pattern, options | RegexOptions.CultureInvariant, Timeout);
        return new BettererTest(name, context => context.FindFiles(includes, excludes, directory).SelectMany(file => Search(file, regex)));
    }

    private static IEnumerable<BettererIssue> Search(string file, Regex regex)
    {
        var text = File.ReadAllText(file);

        // Git checks out CRLF on Windows and LF elsewhere, but the results are shared. In .NET, `$` does not match
        // before \r while `.` matches it, so they would differ. Leave \r to patterns that ask for it.
        if (!CarriageReturn().IsMatch(regex.ToString()))
        {
            text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        }

        var line = 1;
        var start = 0;
        var end = text.IndexOf('\n');
        foreach (var match in regex.Matches(text).OrderBy(match => match.Index)) // with `RightToLeft`, the last one comes first
        {
            while (end >= 0 && end < match.Index)
            {
                line++;
                start = end + 1;
                end = text.IndexOf('\n', start);
            }

            yield return new BettererIssue(Shorten(match.Value)) { File = file, Line = line, Column = match.Index - start + 1 };
        }
    }

    private static string Shorten(string value)
    {
        var line = Whitespace().Replace(value, " ").Trim();
        return line.Length <= MaxLength ? line : $"{line[..(MaxLength - 3)]}...";
    }

    // Every way to write a carriage return in a pattern: as it is, \r, \x0D, \u000D, \cM and the octal \015.
    [GeneratedRegex(@"\r|\\(r|x0[dD]|u000[dD]|c[mM]|0?15)")]
    private static partial Regex CarriageReturn();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
