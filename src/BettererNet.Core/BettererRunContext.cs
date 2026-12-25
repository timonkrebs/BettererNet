using Microsoft.Extensions.FileSystemGlobbing;

namespace BettererNet;

/// <summary>What a test knows about the run it is part of.</summary>
public sealed class BettererRunContext
{
    private readonly Dictionary<object, Task> _shared = [];

    internal BettererRunContext(string baseDirectory) => BaseDirectory = Path.GetFullPath(baseDirectory);

    /// <summary>
    /// The directory in which relative paths start: that of <c>betterer.json</c>, of the script or of the test project.
    /// The results name files relative to it as well, so that they fit on every machine.
    /// </summary>
    public string BaseDirectory { get; }

    /// <summary>The full path of a file or directory. A relative one starts at <see cref="BaseDirectory"/>.</summary>
    public string GetFullPath(string path) => Path.GetFullPath(path, BaseDirectory);

    /// <summary>Find the files to look at.</summary>
    /// <param name="includes">
    /// Globs of the files, such as <c>**/*.cs</c>. One that does not start with <c>*</c>, such as <c>src/**/*.cs</c>, has to
    /// match a file.
    /// </param>
    /// <param name="excludes">
    /// Globs of the files to leave out. Files with the name <c>.betterer.results</c> and those in a folder <c>bin</c>,
    /// <c>obj</c> or <c>.git</c> are always left out, unless <paramref name="directory"/> names that folder.
    /// </param>
    /// <param name="directory">The directory to search, in which the globs start. Defaults to <see cref="BaseDirectory"/>.</param>
    /// <returns>The full paths, in the same order on every machine.</returns>
    /// <exception cref="InvalidDataException">There is no such file.</exception>
    public IReadOnlyList<string> FindFiles(
        IEnumerable<string> includes, IEnumerable<string>? excludes = null, string? directory = null)
    {
        var root = GetFullPath(directory ?? string.Empty);
        var (included, excluded) = (includes.ToList(), excludes?.ToList() ?? []);
        if (included.Concat(excluded).FirstOrDefault(glob => glob.Split('/', '\\').Contains("..")) is { } outside)
        {
            // It has no effect in the excludes, and they have none on such an include.
            throw new ArgumentException($"'{outside}' leaves the directory. Name the directory to search instead.");
        }

        var files = included.SelectMany(Match).Distinct().OrderBy(file => file.Replace('\\', '/'), StringComparer.Ordinal).ToList();

        // Looking at nothing would pass for a perfect result.
        return files.Count > 0 ? files : throw NothingMatches(string.Join(", ", included));

        List<string> Match(string glob)
        {
            var matcher = new Matcher();
            matcher.AddInclude(glob);

            // What a build writes is not there on a new clone. The results file repeats what was found, so searching it would
            // find more in every run.
            matcher.AddExcludePatterns([.. excluded, "**/bin/**", "**/obj/**", "**/.git/**", $"**/{BettererResultsFile.DefaultFileName}"]);
            var matches = matcher.GetResultsInFullPath(root).ToList();

            // If somebody moves a folder that a glob names, all of its issues would seem to be fixed.
            return matches.Count > 0 || glob.StartsWith('*') ? matches : throw NothingMatches(glob);
        }

        InvalidDataException NothingMatches(string globs) => new($"No file in '{root}' matches {globs}.");
    }

    /// <summary>Do some work once for all tests of the run that need it.</summary>
    internal Task<T> ShareAsync<T>(object key, Func<Task<T>> work)
    {
        if (!_shared.TryGetValue(key, out var result))
        {
            _shared[key] = result = work();
        }

        return (Task<T>)result;
    }

    /// <summary>The path as it is recorded: relative to <see cref="BaseDirectory"/>, with slashes.</summary>
    internal string MakePortable(string file)
    {
        if (file.Contains("://", StringComparison.Ordinal))
        {
            return file; // the address of a web page, for example
        }

        // A path that has only the root of the file system in common comes from another machine, such as a container.
        // The way there would differ between the machines that use the results, the path does not.
        file = file.Replace('\\', '/');
        var top = FirstFolder(BaseDirectory.Replace('\\', '/'));
        return Path.IsPathRooted(file) && !string.IsNullOrEmpty(top) && FirstFolder(file) != top
            ? file
            : Path.GetRelativePath(BaseDirectory, GetFullPath(file)).Replace('\\', '/');

        static string? FirstFolder(string path) => path.Split('/').ElementAtOrDefault(1)?.ToUpperInvariant();
    }
}
