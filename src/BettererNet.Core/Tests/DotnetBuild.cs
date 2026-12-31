using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BettererNet;

/// <summary>Runs <c>dotnet build</c> and reads what the compiler reported for each project.</summary>
/// <param name="Project">Full path of the project or solution, or of the directory that holds it.</param>
/// <param name="Configuration">The configuration to build, or <c>null</c> for the default.</param>
/// <param name="Context">The run that needs the results.</param>
internal sealed partial record DotnetBuild(string Project, string? Configuration, BettererRunContext Context)
{
    private const int MaxErrorsShown = 10;

    // MSBuild adds this to every project. The report of the compiler stays next to its other intermediate files: a project
    // that is up to date is not compiled again, but its report is still there.
    private const string Targets = """
        <Project>
          <!-- To compile XAML, WPF also builds a temporary project with a random name. The real one contains the same code. -->
          <Target Name="BettererRequestReport" BeforeTargets="CoreCompile" Condition="'$(MSBuildProjectExtension)' != '.fsproj' and !$(MSBuildProjectName.EndsWith('_wpftmp'))">
            <PropertyGroup>
              <BettererLastReport>$([MSBuild]::NormalizePath('$(MSBuildProjectDirectory)', '$(IntermediateOutputPath)', '$(TargetName).betterer.sarif'))</BettererLastReport>
              <!-- A compilation can fail or be stopped, and a project can be built several times with different settings. So each build has a report of its own. -->
              <BettererReport>$(BettererReports)/$([System.Guid]::NewGuid()).sarif</BettererReport>
              <ErrorLog>$(BettererReport),version=2.1</ErrorLog>
            </PropertyGroup>
            <ItemGroup>
              <BettererInput Include="@(Compile);@(EditorConfigFiles);@(AdditionalFiles);@(Analyzer);@(ReferencePathWithRefAssemblies);$(ResolvedCodeAnalysisRuleSet);$(MSBuildAllProjects);$(DirectoryBuildPropsPath);$(DirectoryBuildTargetsPath);$(RoslynTargetsPath)" />
              <!-- Compile when the report is missing or older than the inputs, even if the assembly is up to date. -->
              <CustomAdditionalCompileInputs Include="$(BettererLastReport).inputs" />
              <CustomAdditionalCompileOutputs Include="$(BettererLastReport)" />
            </ItemGroup>
            <PropertyGroup>
              <!-- The settings are in the list, too, because each build can have others. And MSBuildAllProjects only names the newest project file, which somebody may have saved since MSBuild has read it. -->
              <BettererInputs>@(BettererInput->'%(FullPath) %(ModifiedTime)');$(NoWarn)|$(WarningLevel)|$(TreatWarningsAsErrors)|$(WarningsAsErrors)|$(WarningsNotAsErrors)|$(Nullable)|$(Features)|$(AnalysisLevel)|$(AnalysisMode)|$(RunAnalyzers)|$(RunAnalyzersDuringBuild)|$(GenerateDocumentationFile)</BettererInputs>
            </PropertyGroup>
            <!-- MSBuild only notices what is newer than the report, not what is gone, has its old time again, or was saved while the compiler was running. -->
            <WriteLinesToFile File="$(BettererLastReport).inputs" Overwrite="true" WriteOnlyWhenDifferent="true" Lines="$(BettererInputs)" />
          </Target>
          <!-- There is no report if a project compiles nothing, for example with the SDK Microsoft.Build.NoTargets. -->
          <Target Name="BettererListReport" AfterTargets="CoreCompile" Condition="Exists('$(BettererReport)') or Exists('$(BettererLastReport)')">
            <!-- Again, because another run may have seen newer files in the meantime. -->
            <WriteLinesToFile File="$(BettererLastReport).inputs" Overwrite="true" WriteOnlyWhenDifferent="true" Lines="$(BettererInputs)" />
            <Copy Condition="Exists('$(BettererReport)')" SourceFiles="$(BettererReport)" DestinationFiles="$(BettererLastReport)" />
            <Copy Condition="!Exists('$(BettererReport)')" SourceFiles="$(BettererLastReport)" DestinationFiles="$(BettererReport)" />
            <ItemGroup>
              <BettererPackages Include="$(NuGetPackageFolders)" />
              <BettererAssembly Include="@(IntermediateAssembly);@(ReferencePathWithRefAssemblies)" />
              <BettererAssembly Include="@(Analyzer)" Condition="'$(_SkipAnalyzers)' != 'true'" />
            </ItemGroup>
            <WriteLinesToFile File="$(BettererReport).txt" Lines="Report=$(BettererReport);Project=$(MSBuildProjectFullPath);Nullable=$(Nullable);@(BettererPackages->'Packages=%(Identity)');@(BettererAssembly->'Assembly=%(FullPath)');@(Compile->'Source=%(FullPath)')" />
          </Target>
        </Project>
        """;

    // Builds of the same projects write to the same files, so there is only ever one at a time.
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <exception cref="InvalidOperationException">The build failed, or compiled nothing.</exception>
    public async Task<DotnetBuildResult> RunAsync()
    {
        await OneAtATime.WaitAsync().ConfigureAwait(false);
        try
        {
            var directory = Directory.CreateTempSubdirectory("betterernet-");
            try
            {
                await BuildAsync(directory.FullName).ConfigureAwait(false);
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

    private async Task BuildAsync(string reports)
    {
        if (!Path.Exists(Project))
        {
            throw new FileNotFoundException($"'{Project}' does not exist.");
        }

        var targets = Path.Combine(reports, "betterer.targets");
        await File.WriteAllTextAsync(targets, Targets).ConfigureAwait(false);
        File.SetLastWriteTimeUtc(targets, DateTime.UnixEpoch); // a new file in a project makes MSBuild compile it again

        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Directory.Exists(Project) ? Project : Path.GetDirectoryName(Project), // where the search for global.json starts
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                "build", Project, "--nologo", "--verbosity", "quiet",
                "--consoleLoggerParameters:ErrorsOnly;NoSummary;DisableConsoleColor",
                $"--property:CustomAfterDirectoryBuildTargets={Escape(targets)}",
                $"--property:BettererReports={Escape(reports)}", // Projects may ask for it, as the documentation says.
            },
        };

        if (Configuration is not null)
        {
            startInfo.ArgumentList.Add("--configuration");
            startInfo.ArgumentList.Add(Configuration);
        }

        // The messages are part of the baseline, so they must not depend on the language of the machine.
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        // `dotnet` uses this one to hand the language on to the compilers, and keeps it if it exists, as in a local tool or a
        // script. So it has to go. With `en`, a project would not build in the invariant mode, which knows no languages.
        startInfo.Environment.Remove("PreferredUILang");

        startInfo.Environment["MSBUILDTERMINALLOGGER"] = "off"; // it always colors the errors

        // `dotnet test` sets this. It makes MSBuild hand its output on to the processes that it leaves running for
        // the next build, and then waiting for the end of that output takes many minutes.
        startInfo.Environment.Remove("MSBUILDENSURESTDOUTFORTASKPROCESSES");

        using var build = Process.Start(startInfo)!;
        var output = await Task.WhenAll(build.StandardError.ReadToEndAsync(), build.StandardOutput.ReadToEndAsync()).ConfigureAwait(false);
        await build.WaitForExitAsync().ConfigureAwait(false);
        if (build.ExitCode != 0)
        {
            throw new InvalidOperationException($"'{Project}' does not build, so its warnings are unknown.{DescribeErrors(string.Concat(output))}");
        }
    }

    private DotnetBuildResult ReadReports(DirectoryInfo directory)
    {
        var entries = directory.GetFiles("*.txt");
        if (entries.Length == 0)
        {
            // Without a report there are no issues either, which would pass for a perfect result.
            throw new InvalidOperationException($"'{Project}' contains no C# or Visual Basic project, so there is nothing to check.");
        }

        var projects = entries
            .Select(entry => File.ReadLines(entry.FullName).Select(line => line.Split('=', 2)).ToLookup(line => line[0], line => line[1]))
            .ToList();
        var issues = new List<(BettererIssue Issue, string End)>();
        var rules = new Dictionary<string, bool>();
        foreach (var project in projects)
        {
            var report = SarifReport.Read(project["Report"].Single());
            var packages = project["Packages"].Select(folder => Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar).ToArray();
            issues.AddRange(report.Results.Select(result => (result.Issue with
            {
                File = MakePathPortable(result.Issue.File ?? project["Project"].Single(), packages),
                Message = MakePortable(result.Issue.Message.Split('\n')[0].TrimEnd(), packages), // what follows is the stack trace of an analyzer
            }, result.End)));
            foreach (var (id, isOff) in report.AnalyzerRules)
            {
                rules[id] = isOff && rules.GetValueOrDefault(id, true);
            }
        }

        return new DotnetBuildResult
        {
            // The compiler sees a file once for each project that contains it, and once for each target framework. If they do
            // not agree how severe an issue is, the worse counts.
            Issues =
            [
                .. issues.OrderByDescending(result => result.Issue.Severity)
                    .DistinctBy(result => (result.Issue with { Level = "none" }, result.End))
                    .Select(result => result.Issue),
            ],
            Rules = rules,
            EnablesNullable = projects.SelectMany(project => project["Nullable"]).Any(value => value.ToLowerInvariant() is "enable" or "warnings"),
            Sources = projects.SelectMany(project => project["Source"]).ToHashSet(),
            Assemblies = projects.SelectMany(project => project["Assembly"]).ToHashSet(),
        };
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
    // be in the base directory, so this replaces every path that starts with the same top directory. Other texts can start
    // like that, too, such as the route /home/index, but then there is no such folder.
    private string MakePortable(string message, params string[] packageFolders)
    {
        var root = Context.BaseDirectory;
        var end = root.IndexOf(Path.DirectorySeparatorChar, Path.GetPathRoot(root)!.Length);
        var top = (end < 0 ? root : root[..end]) + Path.DirectorySeparatorChar;
        var starts = string.Join('|', packageFolders.Append(top).Select(Regex.Escape));
        return Regex.Replace(
            message,
            $@"(?<!\w)(?<folder>({starts})[^'"":/\\]*)[^'"":]*(?<!\s)",
            path => Path.Exists(path.Groups["folder"].Value) ? MakePathPortable(path.Value, packageFolders) : path.Value);
    }

    // Every machine keeps the NuGet packages somewhere else, so their files always get the path of the default folder.
    private string MakePathPortable(string path, string[] packageFolders)
    {
        var packages = Array.Find(packageFolders, folder => path.StartsWith(folder, StringComparison.Ordinal));
        return Context.MakePortable(packages is null ? path : "~/.nuget/packages/" + path[packages.Length..]);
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
