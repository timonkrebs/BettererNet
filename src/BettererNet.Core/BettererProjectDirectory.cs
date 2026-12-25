namespace BettererNet;

/// <summary>Finds the directory of the test project that is running.</summary>
internal static class BettererProjectDirectory
{
    /// <summary>The directory of the project file, where the results file is by default.</summary>
    /// <param name="callerFilePath">A source file of the test project.</param>
    /// <param name="output">Where the test project was built.</param>
    /// <exception cref="DirectoryNotFoundException">The directory cannot be determined.</exception>
    public static string Find(string callerFilePath, string output)
    {
        // Normally the parent of bin/. With the SDK's artifacts layout that parent is artifacts/, which is
        // no project directory (and usually ignored by git), so go by the calling source file instead.
        var bin = Ancestors(output).FirstOrDefault(directory =>
            string.Equals(directory.Name, "bin", StringComparison.OrdinalIgnoreCase) && IsProjectDirectory(directory.Parent));

        return bin?.Parent!.FullName
            ?? SourceFileCandidates(callerFilePath, output)
                .Where(File.Exists)
                .SelectMany(file => Ancestors(Path.GetDirectoryName(file)!))
                .FirstOrDefault(IsProjectDirectory)?.FullName
            ?? throw new DirectoryNotFoundException(
                $"Cannot find the directory of the test project. Set {nameof(Betterer)}.{nameof(Betterer.BaseDirectory)} to a full path.");
    }

    private static IEnumerable<string> SourceFileCandidates(string callerFilePath, string output)
    {
        yield return callerFilePath;

        // CI builds with ContinuousIntegrationBuild record source paths as /_/<path in the repository>.
        if (callerFilePath.StartsWith("/_", StringComparison.Ordinal) && callerFilePath.IndexOf('/', 1) is > 0 and var root)
        {
            foreach (var directory in Ancestors(output))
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

    private static bool IsProjectDirectory(DirectoryInfo? directory) => directory?.EnumerateFiles("*.*proj").Any() == true;
}
