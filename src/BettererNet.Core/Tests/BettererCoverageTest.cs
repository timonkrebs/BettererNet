using System.Xml;
using System.Xml.Linq;

namespace BettererNet;

/// <summary>
/// Tracks uncovered lines with a report in the Cobertura format, such as the one that
/// <c>dotnet test --collect:"XPlat Code Coverage"</c> writes.
/// </summary>
public static class BettererCoverageTest
{
    /// <summary>Create a test in which every uncovered line of a report is an issue.</summary>
    /// <param name="name">The name of the test. Its result is recorded under this name.</param>
    /// <param name="reportPath">The path of the report. A relative one starts at <see cref="BettererRunContext.BaseDirectory"/>.</param>
    public static BettererTest Create(string name, string reportPath) =>
        new(name, context => Read(context.GetFullPath(reportPath), context).Distinct()); // a line can belong to several classes

    private static IEnumerable<BettererIssue> Read(string reportPath, BettererRunContext context)
    {
        // The report may come from somewhere else, so do not load or expand what it refers to.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(reportPath, settings);
        var document = XDocument.Load(reader);

        var classes = document.Descendants("class").Where(element => !string.IsNullOrEmpty((string?)element.Attribute("filename"))).ToList();
        if (classes.Count == 0)
        {
            // Another format (e.g. OpenCover) or an empty run: no uncovered lines would pass for full coverage.
            throw new InvalidDataException($"'{reportPath}' contains no coverage data in Cobertura format.");
        }

        // The report can name directories that its paths start at. coverlet names the deepest one that holds every
        // covered file, so it moves as soon as another project is covered.
        var sources = document.Descendants("source").Select(element => element.Value).ToList();

        return
            from element in classes
            let name = element.Attribute("filename")!.Value
            let path = sources.Select(source => Path.Combine(context.BaseDirectory, source, name)).FirstOrDefault(File.Exists) ?? name
            let file = context.MakePortable(path)
            where !file.Split('/').Contains("obj") // generated code: it is not on the disk, so nobody knows where its path starts
            from line in element.Elements("lines").Elements("line")
            where (long?)line.Attribute("hits") is null or 0
            select new BettererIssue("Uncovered line") { File = file, Line = (int?)line.Attribute("number") ?? 0 };
    }
}
