namespace BettererNet.Cli;

/// <summary>Names files the way CI systems and code scanning expect it: from the root of the repository.</summary>
internal static class BettererRepositoryPath
{
    /// <summary>The path from the root of the repository, or the path as it is if there is no such file.</summary>
    /// <param name="file">The path in the result of a test.</param>
    /// <param name="baseDirectory">The directory that the path is relative to, if the test names one.</param>
    public static string Of(string file, string? baseDirectory)
    {
        // Paths of a test that does not say where they start are most likely relative to the current directory.
        var root = Path.GetFullPath(baseDirectory ?? string.Empty, Directory.GetCurrentDirectory());
        var repository = root;
        while (repository is not null && !Path.Exists(Path.Combine(repository, ".git")))
        {
            repository = Path.GetDirectoryName(repository);
        }

        var path = Path.GetFullPath(file, root);
        return repository is not null && File.Exists(path)
            ? Path.GetRelativePath(repository, path).Replace(Path.DirectorySeparatorChar, '/')
            : file;
    }
}
