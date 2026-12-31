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
    // The size in bytes comes first and tells where an ID ends. For UTF-16, it is twice the length, or one more.
    private bool IsInAssembly(string id)
    {
        var pattern = new Regex(
            $@"(?<=(?<name>DiagnosticId)?(?<size>.)){id.Replace("*", @"\w{0,30}")}",
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return (
            from assembly in Assemblies
            from match in pattern.Matches(Encoding.Latin1.GetString(File.ReadAllBytes(assembly)).Replace("\0", string.Empty))
            let size = match.Groups["size"].Value[0]
            from length in new[] { size, size / 2 }
            where length <= match.Length
            let text = match.Value[..length]

            // Many other texts match a pattern with a *. So it has to be in [Obsolete(DiagnosticId = "...")], or to look like an ID.
            where DiagnosticFilter.Matches(id, text) && (!id.Contains('*') || match.Groups["name"].Success || UsualId().IsMatch(text))
            select text).Any();
    }

    [GeneratedRegex(@"^(?=.{4})[A-Za-z_]+[0-9]+$")]
    private static partial Regex UsualId();

    [GeneratedRegex(@"^\s*#\s*nullable\s+enable(?!\s+annotations)", RegexOptions.Multiline)]
    private static partial Regex NullableDirective();

    // Those with AD are about analyzers that crashed.
    [GeneratedRegex(@"^(CS|BC|AD)[\d*]+$", RegexOptions.IgnoreCase)]
    private static partial Regex CompilerWarning();
}
