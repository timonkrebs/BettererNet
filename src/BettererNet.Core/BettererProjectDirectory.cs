using System.Runtime.CompilerServices;

namespace BettererNet;

/// <summary>Finds the directory of the test project that is running.</summary>
public static class BettererProjectDirectory
{
    /// <summary>The directory of the project file, where the results file is by default.</summary>
    /// <param name="callerFilePath">A source file of the test project. Defaults to the calling one.</param>
    /// <exception cref="DirectoryNotFoundException">The directory cannot be determined.</exception>
    public static string Find([CallerFilePath] string callerFilePath = "")
    {
        // Normally the parent of bin/. With the SDK's artifacts layout that parent is artifacts/, which is
        // no project directory (and usually ignored by git), so go by the calling source file instead.
        var bin = Ancestors(AppContext.BaseDirectory).FirstOrDefault(directory =>
            string.Equals(directory.Name, "bin", StringComparison.OrdinalIgnoreCase) && IsProjectDirectory(directory.Parent));

        return bin?.Parent!.FullName
            ?? SourceFileCandidates(callerFilePath)
                .Where(File.Exists)
                .SelectMany(file => Ancestors(Path.GetDirectoryName(file)!))
                .FirstOrDefault(IsProjectDirectory)?.FullName
            ?? throw new DirectoryNotFoundException(
                $"Cannot find the test project's directory for {BettererResultsFile.DefaultFileName}. Pass resultsPath to the Betterer constructor.");
    }

    private static IEnumerable<string> SourceFileCandidates(string callerFilePath)
    {
        yield return callerFilePath;

        // CI builds with ContinuousIntegrationBuild record source paths as /_/<path in the repository>.
        if (callerFilePath.StartsWith("/_", StringComparison.Ordinal) && callerFilePath.IndexOf('/', 1) is > 0 and var root)
        {
            foreach (var directory in Ancestors(AppContext.BaseDirectory))
            {
                yield return Path.Combine(directory.FullName, callerFilePath[(root + 1)..]);
            }
        }
    }

    private static IEnumerable<DirectoryInfo> Ancestors(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
        {
            yield return directory;
        }
    }

    private static bool IsProjectDirectory(DirectoryInfo? directory) =>
        directory is { Exists: true } && directory.EnumerateFiles("*.*proj").Any();
}
