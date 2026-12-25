namespace BettererNet;

/// <summary>Names files the way CI systems and code scanning expect it: from the root of the repository.</summary>
internal static class BettererRepositoryPath
{
    /// <summary>The path from the root of the repository, or the path as it is if there is no such file.</summary>
    /// <param name="file">The path of an issue.</param>
    /// <param name="baseDirectory">The directory in which it starts.</param>
    public static string Of(string file, string baseDirectory)
    {
        var path = Path.GetFullPath(file, baseDirectory);
        return FindRoot(baseDirectory) is { } root && File.Exists(path)
            ? Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/')
            : file;
    }

    /// <summary>The root of the repository that a directory belongs to, if there is one.</summary>
    public static string? FindRoot(string? directory)
    {
        while (directory is not null && !Path.Exists(Path.Combine(directory, ".git")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory;
    }
}
