using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>Selects the diagnostics of compilers, analyzers and <c>dotnet format</c> by their IDs.</summary>
internal sealed partial class DiagnosticFilter
{
    // The compiler's own "nullable" group: exactly what <WarningsAsErrors>nullable</WarningsAsErrors> covers.
    internal static readonly string[] NullableWarnings =
    [
        "CS8597", "CS8600", "CS8601", "CS8602", "CS8603", "CS8604", "CS8605", "CS8607", "CS8608", "CS8609",
        "CS8610", "CS8611", "CS8612", "CS8613", "CS8614", "CS8615", "CS8616", "CS8617", "CS8618", "CS8619",
        "CS8620", "CS8621", "CS8622", "CS8624", "CS8625", "CS8629", "CS8631", "CS8632", "CS8633", "CS8634",
        "CS8643", "CS8644", "CS8645", "CS8655", "CS8667", "CS8669", "CS8670", "CS8714", "CS8762", "CS8763",
        "CS8764", "CS8765", "CS8766", "CS8767", "CS8768", "CS8769", "CS8770", "CS8774", "CS8775", "CS8776",
        "CS8777", "CS8819", "CS8824", "CS8825", "CS8847", "CS9158", "CS9159", "CS9264",
    ];

    private readonly IReadOnlyList<string> _patterns;

    /// <param name="diagnostics">IDs, in which <c>*</c> stands for any characters, or <c>nullable</c>.</param>
    /// <exception cref="ArgumentException">One of them cannot be an ID, or there is none.</exception>
    public DiagnosticFilter(IEnumerable<string> diagnostics)
    {
        // An empty list, or an ID such as "CS8602;CS8603" or "nulable", matches nothing, which would pass for a perfect result.
        var ids = diagnostics.ToList();
        if (ids.Count == 0)
        {
            throw new ArgumentException("The list of diagnostics is empty.");
        }

        if (ids.Find(id => !Pattern().IsMatch(id)) is { } wrong)
        {
            throw new ArgumentException($"'{wrong}' is not a diagnostic ID.");
        }

        _patterns = [.. ids.SelectMany(id => id.Equals("nullable", StringComparison.OrdinalIgnoreCase) ? NullableWarnings : [id])];
    }

    public bool Includes(string? id) => _patterns.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, id));

    // An ID has a digit or a capital, so another word in lower case is a typo.
    [GeneratedRegex(@"^(nullable|(?!\d|[a-z]+$)[\w*]+)$")]
    internal static partial Regex Pattern();
}
