using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>Runs <c>dotnet build</c> and reads what the compiler reported for each project.</summary>
/// <param name="Project">Full path of the project or solution, or of the directory that holds it.</param>
/// <param name="Configuration">The configuration to build, or <c>null</c> for the default.</param>
/// <param name="BaseDirectory">The directory the paths in the results are relative to.</param>
internal sealed partial record DotnetBuild(string Project, string? Configuration, string BaseDirectory)
{
    private const int MaxErrorsShown = 10;

    // MSBuild adds this to every project. The compiler writes its report next to its other intermediate files,
    // where it stays: a project that is up to date is not compiled again, but its report is still there.
    private const string Targets = """
        <Project>
          <Target Name="BettererRequestReport" BeforeTargets="CoreCompile" Condition="'$(MSBuildProjectExtension)' != '.fsproj'">
            <PropertyGroup>
              <BettererReport>$([MSBuild]::NormalizePath('$(MSBuildProjectDirectory)', '$(IntermediateOutputPath)', '$(TargetName).betterer.sarif'))</BettererReport>
              <!-- Relative to the project, because the compiler would split the option at a comma in the path. -->
              <ErrorLog>$([MSBuild]::MakeRelative('$(MSBuildProjectDirectory)', '$(BettererReport)')),version=2.1</ErrorLog>
            </PropertyGroup>
            <ItemGroup>
              <!-- Compile when the report is missing or older than the sources, even if the assembly is up to date. -->
              <CustomAdditionalCompileOutputs Include="$(BettererReport)" />
            </ItemGroup>
          </Target>
          <Target Name="BettererListReport" AfterTargets="CoreCompile" Condition="Exists('$(BettererReport)')">
            <WriteLinesToFile File="$(BettererReports)/$([System.Guid]::NewGuid()).txt" Lines="$(BettererReport);$(MSBuildProjectFullPath);$(NuGetPackageFolders)" />
          </Target>
        </Project>
        """;

    // Builds of the same projects write to the same files, so there is only ever one at a time.
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    // The tests of one run judge the same code, so they share a build.
    private static readonly ConditionalWeakTable<BettererRunContext, ConcurrentDictionary<DotnetBuild, Lazy<Task<IReadOnlyList<SarifResult>>>>> Runs = [];

    /// <summary>The directory of a project or solution, or the path itself if it is a directory.</summary>
    public static string DirectoryOf(string project) => Directory.Exists(project) ? project : Path.GetDirectoryName(project)!;

    /// <summary>What the compiler reported for all projects. Results without a location are about the project file.</summary>
    /// <exception cref="InvalidOperationException">The build failed, or compiled nothing.</exception>
    public Task<IReadOnlyList<SarifResult>> RunAsync(BettererRunContext context, CancellationToken cancellationToken) =>
        Runs.GetOrCreateValue(context)
            .GetOrAdd(this, build => new Lazy<Task<IReadOnlyList<SarifResult>>>(() => build.BuildAsync(cancellationToken)))
            .Value;

    private async Task<IReadOnlyList<SarifResult>> BuildAsync(CancellationToken cancellationToken)
    {
        await OneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Directory.CreateTempSubdirectory("betterernet-");
            try
            {
                await BuildAsync(directory.FullName, cancellationToken).ConfigureAwait(false);
                return ReadReports(directory);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task BuildAsync(string reports, CancellationToken cancellationToken)
    {
        if (!Path.Exists(Project))
        {
            throw new FileNotFoundException($"'{Project}' does not exist.");
        }

        var targets = Path.Combine(reports, "betterer.targets");
        await File.WriteAllTextAsync(targets, Targets, cancellationToken).ConfigureAwait(false);
        File.SetLastWriteTimeUtc(targets, DateTime.UnixEpoch); // a new file in a project makes MSBuild compile it again

        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = DirectoryOf(Project), // where the search for global.json starts
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList =
            {
                "build", Project, "--nologo", "--verbosity", "quiet", "--consoleLoggerParameters:ErrorsOnly;NoSummary",
                $"--property:CustomAfterMicrosoftCommonTargets={Escape(targets)}",
                $"--property:BettererReports={Escape(reports)}",
            },
        };

        if (Configuration is not null)
        {
            startInfo.ArgumentList.Add("--configuration");
            startInfo.ArgumentList.Add(Configuration);
        }

        // The messages are part of the baseline, so they must not depend on the language of the machine.
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        startInfo.Environment["MSBUILDTERMINALLOGGER"] = "off"; // colors the errors

        // `dotnet test` sets this. It makes MSBuild hand its output on to the processes that it leaves running for
        // the next build, and then waiting for the end of that output takes many minutes.
        startInfo.Environment.Remove("MSBUILDENSURESTDOUTFORTASKPROCESSES");

        var (exitCode, output) = await RunAsync(startInfo, cancellationToken).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"'{Project}' does not build, so its warnings are unknown.{DescribeErrors(output)}");
        }
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken)
    {
        Process process;
        try
        {
            process = Process.Start(startInfo)!;
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException("Cannot start 'dotnet'. A build test needs the .NET SDK.", error);
        }

        using (process)
        {
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
                var errors = process.StandardError.ReadToEndAsync(cancellationToken);
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                return (process.ExitCode, await errors.ConfigureAwait(false) + await output.ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
        }
    }

    private List<SarifResult> ReadReports(DirectoryInfo directory)
    {
        var entries = directory.GetFiles("*.txt");
        if (entries.Length == 0)
        {
            // Without a report there are no issues either, which would pass for a perfect result.
            throw new InvalidOperationException($"'{Project}' contains no C# or Visual Basic project, so there is nothing to check.");
        }

        var results = new List<SarifResult>();
        foreach (var entry in entries)
        {
            var lines = File.ReadAllLines(entry.FullName);
            var packages = lines[2..].Select(folder => Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar).ToArray();
            results.AddRange(SarifReport.Read(lines[0], BaseDirectory).Select(result => result with
            {
                File = MakeRelative(result.File ?? lines[1], packages),
                Message = MakePortable(result.Message.Split('\n')[0].TrimEnd(), packages), // what follows is the stack trace of an analyzer
            }));
        }

        return results;
    }

    private string DescribeErrors(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var errors = lines.Where(line => ErrorLine().IsMatch(line))
            .Select(line => MakePortable(ProjectSuffix().Replace(line, string.Empty)))
            .Distinct()
            .Take(MaxErrorsShown)
            .ToArray();

        // Without a compatible SDK, for example, dotnet explains itself in plain text.
        return string.Concat((errors.Length > 0 ? errors : lines).Select(line => $"{Environment.NewLine}        {line}"));
    }

    // Some messages name a file with its full path, which is different on every machine. The file does not have to
    // be in the base directory, so this replaces every path that starts with the same top directory.
    private string MakePortable(string message, params string[] packageFolders)
    {
        var end = BaseDirectory.IndexOf(Path.DirectorySeparatorChar, Path.GetPathRoot(BaseDirectory)!.Length);
        var top = (end < 0 ? BaseDirectory : BaseDirectory[..end]) + Path.DirectorySeparatorChar;
        var starts = string.Join('|', packageFolders.Append(top).Select(Regex.Escape));
        return Regex.Replace(
            message,
            $@"(?<!\w)({starts})[^'"":]*[^'"":\s]",
            path => MakeRelative(path.Value, packageFolders));
    }

    // Every machine keeps the NuGet packages somewhere else, so their files always get the path of the default folder.
    private string MakeRelative(string path, string[] packageFolders)
    {
        path = Path.GetFullPath(path, BaseDirectory);
        var packages = Array.Find(packageFolders, folder => path.StartsWith(folder, StringComparison.Ordinal));
        return (packages is null ? Path.GetRelativePath(BaseDirectory, path) : "~/.nuget/packages/" + path[packages.Length..])
            .Replace('\\', '/');
    }

    // MSBuild splits a property at these characters and unescapes percent signs.
    private static string Escape(string value) => value.Replace("%", "%25").Replace(";", "%3B").Replace(",", "%2C");

    // The file comes first, if the error has one.
    [GeneratedRegex(@"(^|: )error ")]
    private static partial Regex ErrorLine();

    // MSBuild ends each line with the project it belongs to.
    [GeneratedRegex(@"\s\[[^\[\]]+\]$")]
    private static partial Regex ProjectSuffix();
}
