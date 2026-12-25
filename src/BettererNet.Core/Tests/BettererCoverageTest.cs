using System.Xml;
using System.Xml.Linq;

namespace BettererNet;

/// <summary>
/// Factory for coverage tests backed by a Cobertura XML report (e.g. produced by coverlet via
/// <c>dotnet test --collect:"XPlat Code Coverage"</c>). Each uncovered line becomes a file issue,
/// so the test fails when coverage drops and ratchets up as lines become covered.
/// </summary>
public static class BettererCoverageTest
{
    /// <summary>Create a coverage test from a Cobertura report path. Goal of zero = full coverage.</summary>
    /// <param name="name">The key the result is stored under in the results file.</param>
    /// <param name="coberturaReportPath">Path of the report.</param>
    /// <param name="goal">Optional predicate that marks the test complete once it holds (e.g. <see cref="BettererFileTest.NoIssues"/>).</param>
    /// <param name="deadline">Optional date after which the test fails until the goal is met.</param>
    /// <param name="baseDirectory">
    /// File paths are stored relative to this directory, so that the results file fits every machine.
    /// Defaults to the directory of the report.
    /// </param>
    public static BettererTest<BettererFileIssues> Create(
        string name,
        string coberturaReportPath,
        Func<BettererFileIssues, bool>? goal = null,
        DateTimeOffset? deadline = null,
        string? baseDirectory = null)
    {
        var root = Path.GetFullPath(baseDirectory ?? Path.GetDirectoryName(Path.GetFullPath(coberturaReportPath))!);
        return BettererFileTest.Create(
            name,
            () => Parse(coberturaReportPath, root),
            goal,
            deadline);
    }

    private static BettererFileIssues Parse(string reportPath, string baseDirectory)
    {
        // Parse the (potentially untrusted) report without resolving external entities or
        // expanding a DTD, guarding against XXE and entity-expansion (billion-laughs) attacks.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersFromEntities = 0,
        };
        using var reader = XmlReader.Create(reportPath, settings);
        var document = XDocument.Load(reader);

        var classes = document.Descendants("class").Where(element => !string.IsNullOrEmpty((string?)element.Attribute("filename"))).ToList();
        if (classes.Count == 0)
        {
            // Another format (e.g. OpenCover) or an empty run: no uncovered lines would pass for full coverage.
            throw new InvalidDataException($"'{reportPath}' contains no coverage data in Cobertura format.");
        }

        // The report can name directories that its paths start at. coverlet names the deepest one that holds every
        // covered file, so it moves as soon as another project is covered and is no base for the results.
        var sources = document.Descendants("source").Select(element => element.Value).ToList();
        var issues = new BettererFileIssues { BaseDirectory = baseDirectory };

        // A source file can be split across multiple <class> elements (partial classes), so
        // dedupe by (file, line) to avoid counting an uncovered line more than once.
        var seen = new HashSet<(string File, int Line)>();

        foreach (var classElement in classes)
        {
            var name = classElement.Attribute("filename")!.Value;
            var path = sources.Select(source => Path.Combine(baseDirectory, source, name)).FirstOrDefault(File.Exists) ?? name;
            var lines = classElement.Element("lines");
            if (lines is null)
            {
                continue;
            }

            foreach (var line in lines.Elements("line"))
            {
                if (((int?)line.Attribute("hits") ?? 0) != 0)
                {
                    continue;
                }

                var number = (int?)line.Attribute("number") ?? 0;
                if (seen.Add((path, number)))
                {
                    issues.Add(path, number, column: 1, length: 0, message: "Uncovered line");
                }
            }
        }

        return issues;
    }
}
