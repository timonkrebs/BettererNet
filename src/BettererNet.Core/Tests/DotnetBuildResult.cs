using System.Text;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>What the compiler reported for all projects of a build, and what it could have reported.</summary>
internal sealed partial class DotnetBuildResult
{
    /// <summary>What it reported. An issue without a location is about the project file.</summary>
    public required IReadOnlyList<BettererIssue> Issues { get; init; }

    /// <summary>The rules of all analyzers that ran, and whether every project switches them off.</summary>
    public required IReadOnlyDictionary<string, bool> Rules { get; init; }

    /// <summary>Whether a project enables the warnings about nullable reference types.</summary>
    public required bool EnablesNullable { get; init; }

    /// <summary>The code of all projects.</summary>
    public required IReadOnlyCollection<string> Sources { get; init; }

    /// <summary>The assemblies of the projects, those they use, and the analyzers that ran.</summary>
    public required IReadOnlyCollection<string> Assemblies { get; init; }

    /// <summary>Explain why a diagnostic was not found if it cannot be, because this would pass for a perfect result.</summary>
    /// <param name="id">The ID, in which <c>*</c> stands for any characters, or <c>nullable</c>.</param>
    /// <returns>The reason, or <c>null</c> if there is none, or nobody knows it.</returns>
    public string? ExplainMissing(string id)
    {
        if (Issues.Any(issue => DiagnosticFilter.Matches(id, issue.Rule)))
        {
            return null;
        }

        if (DiagnosticFilter.NeedsNullable(id))
        {
            return EnablesNullable || Sources.Any(source => NullableDirective().IsMatch(File.ReadAllText(source)))
                ? null
                : $"'{id}' finds nothing, because no project has <Nullable>enable</Nullable>.";
        }

        var isOff = Rules.Where(rule => DiagnosticFilter.Matches(id, rule.Key)).Select(rule => rule.Value).ToList();
        if (isOff.Count > 0)
        {
            return isOff.Contains(false) ? null : $"'{id}' is off in every project, so it finds nothing. Give it at least the severity 'suggestion'.";
        }

        // The compiler does not tell which of its own warnings are off.
        return CompilerWarning().IsMatch(id) || IsInAssembly(id) ? null
            : id.StartsWith("IDE", StringComparison.OrdinalIgnoreCase)
                ? $"No analyzer that runs knows '{id}'. The IDE rules need <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>."
                : $"No analyzer that runs knows '{id}'.";
    }

    // Source generators do not declare what they report, and an obsolete or experimental API can have an ID of its own. But the
    // IDs are in their assemblies, as UTF-8 in an attribute and as UTF-16 in the code. Without the zeros, both are the same.
    // The length in bytes comes first, so a part of another ID does not count. With a *, nobody knows the length, but no text
    // may go on in front.
    private bool IsInAssembly(string id)
    {
        var start = id.Contains('*') ? @"(?<![\w ])" : $@"[\x{(byte)id.Length:x2}\x{(byte)((2 * id.Length) + 1):x2}]";
        var text = new Regex(start + id.Replace("*", @"\w*\d"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return Assemblies.Any(assembly => text.IsMatch(Encoding.Latin1.GetString(File.ReadAllBytes(assembly)).Replace("\0", string.Empty)));
    }

    [GeneratedRegex(@"^\s*#\s*nullable\s+enable(?!\s+annotations)", RegexOptions.Multiline)]
    private static partial Regex NullableDirective();

    // Those with AD are about analyzers that crashed.
    [GeneratedRegex(@"^(CS|BC|AD)[\d*]+$", RegexOptions.IgnoreCase)]
    private static partial Regex CompilerWarning();
}
