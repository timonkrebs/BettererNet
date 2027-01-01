# BettererNet documentation

1. [How it works](#how-it-works)
2. [Packages](#packages)
3. [Command line](#command-line)
4. [Test projects](#test-projects)
5. [Scripts](#scripts)
6. [Options of a test](#options-of-a-test)
7. [Built-in tests](#built-in-tests)
8. [Your own tests](#your-own-tests)
9. [When a run fails](#when-a-run-fails)
10. [The results file](#the-results-file)
11. [Merging branches](#merging-branches)
12. [Reports](#reports)
13. [Questions](#questions)

## How it works

A test measures something. Its result is a list of issues, or a number. What it found last is recorded in the file
`.betterer.results`, which you commit. The next run compares its result with that:

- **Worse:** there is an issue that is not recorded, or the number went up. The run fails, and the file stays as it is.
- **Better:** issues are gone, or the number went down. The run passes and records the progress.
- **Same:** the run passes.

So a team can agree on a rule today and get there one change at a time, without a branch that lives for months.

An issue is recognized by its file, its rule and its message, so it can move within the file. A new issue fails the run,
however many others were fixed at the same time.

Numbers in the message of a rule can change. If the complexity of a method is 14 and only 10 is allowed, 12 is progress,
which the run records. With 15, the issue is new. If the message names the line of other code, as in "duplicates the one
on line 7", that line does not matter.

You can also move and rename files. If a file is gone and its issues are in another one that had none, BettererNet takes
it for the same file. At least half of them have to match, or one if only the folder is another one. The next run records
the new name, but `betterernet ci` passes without that, too.

This has limits. Issues are still new if you move only a part of the code to another file, or if their message names
something that you renamed, such as a class. Accept them with `--update`. And a new issue can pass for an old one that is
gone: in the same file, if it says the same or only has a better number, and in another file, if you delete the old one.
Neither the number of issues nor the numbers in their messages can grow that way.

## Packages

| Package | What is in it |
|---|---|
| `BettererNet.Cli` | The command `betterernet`, for tests in a `betterer.json`. |
| `BettererNet.Core` | Tests in C#, for a test project or a script. |
| `BettererNet.NetArchTest` | Rules for the architecture, written with [NetArchTest.eNhancedEdition](https://github.com/NeVeSpl/NetArchTest.eNhancedEdition). |
| `BettererNet.Roslyn` | Tests that search C# code by its syntax. |

All of them need .NET 10 or a newer version.

## Command line

```bash
dotnet tool install --global BettererNet.Cli --prerelease
```

If you list the tool in a
[tool manifest](https://learn.microsoft.com/dotnet/core/tools/local-tools-how-to-use) instead, everybody has the same
version, and the command is `dotnet betterernet`.

The tests are in a `betterer.json`. `betterernet init` creates one. Its `$schema` lets editors complete and check it.

```json
{
  "results": ".betterer.results",
  "tests": {
    "No TODOs": { "type": "regex", "pattern": "TODO", "includes": ["src/**/*.cs"], "goal": 0, "deadline": "2027-06-30" },
    "Nullable warnings": { "type": "build", "project": "App.slnx", "diagnostics": ["nullable"], "owner": "@platform" },
    "Analyzers": { "type": "sarif", "report": "analysis.sarif", "levels": ["error"], "budget": 50 }
  }
}
```

The results are recorded under the names of the tests. All paths start in the directory of the `betterer.json`.
`results` is optional and has this value by default. Comments are allowed. Unknown keys are errors. JSON needs every `\`
twice, so the pattern `\bTODO\b` is `"\\bTODO\\b"`.

| Command | What it does |
|---|---|
| `betterernet start` | Runs the tests and records progress. Fails if something got worse. This is the default. |
| `betterernet ci` | Runs the tests without recording. Also fails if the results file is [out of date](#when-a-run-fails). |
| `betterernet precommit` | Does the same as `start`, and adds the results file to the commit. For a git hook. |
| `betterernet watch` | Does the same as `start`, again after every change. |
| `betterernet results` | Shows [what is recorded](#the-results-file), without running a test. |
| `betterernet merge` | [Merges](#merging-branches) two versions of the results file. |
| `betterernet init` | Creates a `betterer.json`. |

| Option | Meaning |
|---|---|
| `-c`, `--config <path>` | The `betterer.json` (or `betterer.jsonc`). By default, the one in the current directory. |
| `-r`, `--results <path>` | The results file. By default, the one that the `betterer.json` names, or `.betterer.results` next to it. |
| `-f`, `--filter <regex>` | Only take tests whose name matches, or does not match with a leading `!`. Repeatable. |
| `-u`, `--update` | Accept what got worse, record everything as it is now, and remove the results of [tests that do not exist any more](#the-results-file). |
| `--strict` | Never accept what got worse, not even with `--update`. |
| `-R`, `--reporter <name>` | [How to report](#reports): `console`, `github`, `azure` or `silent`. |
| `--sarif <path>`, `--markdown <path>` | Also write a [report](#reports) to a file. |
| `--automerge` | For `init`: let git [merge](#merging-branches) the results file, instead of creating a `betterer.json`. |
| `-h`, `--help`, `--version` | Show the options of a command, or the version. |

The exit code is 0 if everything is fine, 1 if a test failed, and 2 if the command could not do its work, for example
because of an unknown option. To have no test to run is an error, too, because it is usually a typo.

## Test projects

Add the package `BettererNet.Core` and check a test in any test framework:

```csharp
[Fact]
public Task NoTodos() => new Betterer().AssertAsync(
    BettererRegexTest.Create("No TODOs", "TODO", ["**/*.cs"], directory: "../../src") with { Goal = 0 });
```

- **Paths** start in the directory of the test project. The results file is there, too. If you prefer other places, set
  `new Betterer { BaseDirectory = "../..", ResultsPath = "tests.results" }`.
- **The first issues** need somebody who agrees to them. Run the tests once with the environment variable
  `BETTERER_UPDATE=1`, or write `AssertAsync(test, allowFirstFailure: true)`. `BETTERER_UPDATE=1` also accepts what got
  worse, as `--update` does.
- **On a CI system**, the results file is only read. Progress that is not committed fails there, because it would be
  lost otherwise: run the tests on your machine and commit the file. A CI system is recognized by one of the variables
  `CI`, `TF_BUILD`, `TEAMCITY_VERSION` and `JENKINS_URL`.
- **Names** have to be unique, because the results are recorded by name. In a theory, put the test case into the name,
  and the target framework if the project has several.

## Scripts

Tests in C# do not need a project. A [C# script](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps) can use the
same command line:

```csharp
#:package BettererNet.Core@0.6.2-alpha
#:package BettererNet.NetArchTest@0.6.2-alpha
#:project ../src/App/App.csproj
#:property PublishAot=false

using BettererNet;
using NetArchTest.Rules;

return await BettererCli.RunAsync(
    args,
    BettererArchTest.Create("Domain does not know the database", () => Types.InAssembly(typeof(App.Order).Assembly)
        .That().ResideInNamespace("App.Domain")
        .ShouldNot().HaveDependencyOnAny("App.Database")
        .GetResult()),
    new BettererTest("Public types", _ => typeof(App.Order).Assembly.GetExportedTypes().Length));
```

```bash
dotnet betterer.cs
dotnet betterer.cs -- ci --reporter github
```

- Paths start in the directory of the script, and the results file is there, too. If there is a `betterer.json`, its
  tests run as well. Do not start the tool there any more, because it does not know the tests of the script. With
  `--config`, all paths start in the directory of that file, also those of the script.
- Write `--` before the arguments, or `dotnet` takes some of them for itself, such as `-f`.
- `PublishAot=false` avoids warnings about reflection.
- With central package management, leave out the versions in the script, and add the packages to
  `Directory.Packages.props`.
- `watch` does not compile anything again. After a change to the script or to its projects, start it anew.
- Give the script a directory without a project file, and one that no project includes. Otherwise it is compiled as part
  of that project, which fails.

## Options of a test

| In `betterer.json` | In C# | Meaning |
|---|---|---|
| `goal` | `Goal` | The number, or the number of issues, at which the test is complete. |
| `deadline` | `Deadline` | The last day on which the test may miss its goal. After that day it fails. |
| `budget` | `Budget` | The highest acceptable number, whatever is recorded. A result above it fails and is never recorded, not even with `--update`. |
| `owner` | `Owner` | The person or team who takes care of the issues. The console and `betterernet results` name them. |
| `skip` | `IsSkipped` | Leave the test out for now. What is recorded stays. |
| | `BiggerIsBetter` | For numbers: a bigger one is better. Then the budget is the lowest acceptable number. |
| | `Tolerance` | For numbers that vary from run to run: how far they may be from the recorded one and still count as the same. |

In C#, set them with `with`:

```csharp
BettererRegexTest.Create("No TODOs", "TODO", ["**/*.cs"]) with { Goal = 0, Deadline = new(2027, 6, 30), Owner = "@platform" }
```

## Built-in tests

A test that cannot do its work fails. It never counts as a result without issues. So it is an error if a pattern matches
no file, or if a report is missing, empty, of another kind, or from a tool that says that it failed.

### Build warnings

Every warning of the compiler and the analyzers is an issue. That is the way to adopt nullable reference types or new
analyzer rules one file at a time.

```json
"Nullable warnings": { "type": "build", "project": "App.slnx", "diagnostics": ["nullable"], "configuration": "Release" }
```

```csharp
BettererBuildTest.Create("Nullable warnings", "App.slnx", diagnostics: ["nullable"], configuration: "Release")
```

- `project` is a solution, a project, or the directory that holds it. By default, that is the directory of the
  `betterer.json`.
- Without `diagnostics`, every warning counts. With it, only these rules do, **even if they are just suggestions**. So they
  can stay that in your `.editorconfig`: the normal build is quiet, and a new violation still fails the test. `CA18*`
  stands for all rules that start like this, and `nullable` for all warnings about nullable reference types.
- A rule that is off finds nothing. So the test fails if one of the `diagnostics` is off in every project, or if no
  analyzer knows it. Set `<Nullable>enable</Nullable>` in the projects, and give a rule that is off by default, such as
  `CA1031`, at least the severity `suggestion`. Rules that start with `IDE` also need
  `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`. Those that start with `CA` need
  `<EnableNETAnalyzers>true</EnableNETAnalyzers>` in projects that do not target .NET 5 or later.
- The test cannot tell that a rule is off if it is a warning of the compiler itself, such as `CS1591`, or a code style rule
  that is `silent`, as `IDE0161` is by default. With SDK 7, it never can.
- After the first run, `betterernet results` shows the most frequent rules and the folders with the most issues.
- It is a normal build in place, so projects that did not change are not compiled again. All tests of a run with the
  same project and `configuration` share one build. On a CI system, run `betterernet ci` before you build with the same
  `configuration`. The other way round, everything is compiled twice. An `ErrorLog` that a project sets is not written,
  because the compiler can only write one.
- BettererNet sets the property `BettererReports` for its build. So a condition can switch on rules only there, and your
  normal build stays as quiet and as fast as it is. In a `Directory.Build.props`, this switches on almost all `CA` rules:

  ```xml
  <Project>
    <PropertyGroup Condition="'$(BettererReports)' != ''">
      <AnalysisMode>All</AnalysisMode>
      <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
      <ArtifactsPath>$(MSBuildThisFileDirectory)obj/betterer</ArtifactsPath>
    </PropertyGroup>
  </Project>
  ```

  `ArtifactsPath` gives this build folders of its own, with SDK 8 or later. Otherwise, your next normal build would find
  everything compiled, and not show its errors. The same condition works for a package with analyzers.
- The build has to succeed. Warnings that `TreatWarningsAsErrors` turns into errors break it. So list the ones to track
  in `WarningsNotAsErrors`, or make them a `suggestion`, which never becomes an error.
- Use the same SDK on every machine, because a newer one can report more. A `global.json` pins it. The test needs at
  least SDK 7.0.400.
- Files from NuGet packages are listed under `~/.nuget/packages`, wherever a machine keeps them.
- Do not go through a symbolic link with `--config` or the path of a script. The compiler reports the real path, so
  every issue would count as new.
- F#, Razor views without the source generator (as before .NET 6), and the warnings of NuGet, MSBuild and the SDK, such as
  `NU1903`, are not covered.
- Do not run it inside of `dotnet test`. The files that it wants to write can be in use there. Use the command line or
  a script.

### Regular expressions

Every match is an issue, for example a call that you want to get rid of.

```json
"No Console.WriteLine": { "type": "regex", "pattern": "Console\\.WriteLine", "includes": ["**/*.cs"], "directory": "src" }
```

```csharp
BettererRegexTest.Create("No Console.WriteLine", @"Console\.WriteLine", ["**/*.cs"], directory: "src")
```

- The text of the match tells issues apart, so if it changes, the issue is new. Leave out of the match what may change,
  such as a number. What only has to follow goes into `(?=…)`, which is not a part of the match:
  `Thread\.Sleep(?=\(\d{4,}\))` finds waits of a second or more, however long they are.
- `includes` and `excludes` are globs, which start in `directory`. In a `betterer.json`, `includes` defaults to `**/*.cs`.
  What is in a folder `bin`, `obj` or `.git` is never searched, unless `directory` names that folder. Files with the name
  `.betterer.results` are never searched either.
- A glob that names a folder or a file, such as `src/**/*.cs`, has to match something. Otherwise, all issues in it would
  seem to be fixed after somebody renamed it. One that starts with `*` may match nothing, as long as another one does.
- `^` and `$` stand for the start and the end of the file. After `(?m)`, they stand for those of each line.
- `"ignoreCase": true` ignores the difference between upper and lower case. In C#, there are all `RegexOptions`.
- A file with CRLF is searched as if it had LF, so the results of Windows and Linux are the same. A pattern that asks for a
  carriage return, such as `\r\n`, sees the file as it is.

### Test coverage

Every line that a report in the Cobertura format calls uncovered is an issue.

```bash
rm -rf coverage # every run adds a report
dotnet test --collect "XPlat Code Coverage" --results-directory coverage
cp coverage/*/*.cobertura.xml coverage.cobertura.xml
```

```json
"Coverage": { "type": "coverage", "report": "coverage.cobertura.xml" }
```

```csharp
BettererCoverageTest.Create("Coverage", "coverage.cobertura.xml")
```

- This uses coverlet, so every test project needs the package `coverlet.collector`. The template for MSTest does not add
  it. The collector of Microsoft needs no package: `--collect "Code Coverage;Format=cobertura"`.
- With Microsoft.Testing.Platform, as in TUnit, write
  `dotnet test --coverage --coverage-output-format cobertura --results-directory coverage`. This needs
  `{ "test": { "runner": "Microsoft.Testing.Platform" } }` in the `global.json`. The reports are then in
  `coverage/*.cobertura.xml`.
- Several test projects write a report each. Merge them with
  [ReportGenerator](https://github.com/danielpalme/ReportGenerator) instead of `cp`. This writes `coverage/Cobertura.xml`:
  `reportgenerator "-reports:coverage/**/*.cobertura.xml" -targetdir:coverage -reporttypes:Cobertura`.
  `dotnet-coverage` takes files with the same name in two projects, such as `Program.cs`, for one.
- Generated code in `obj` does not count.
- Check a report on the machine that wrote it. The files of one from a container or another machine are not found, so its
  paths stay as they are, and can change as soon as another project is covered.
- Leave coverlet's option `UseSourceLink` off. With it, the paths contain the hash of the commit, so every commit makes
  all lines new.

### Formatting and code style

Every change that `dotnet format` would make is an issue. Let it write a report, instead of changing the files:

```bash
dotnet format --verify-no-changes --report format.json || true # it ends with 2 if there is something to change
```

```json
"Format": { "type": "format", "report": "format.json", "diagnostics": ["WHITESPACE", "IMPORTS"] }
```

```csharp
BettererFormatTest.Create("Format", "format.json", diagnostics: ["WHITESPACE", "IMPORTS"])
```

Without `diagnostics`, every change counts. For rules that start with `IDE`, a [build test](#build-warnings) is more
exact: this report counts the lines after the changes of whitespace. In a project with several target frameworks, an old
finding in an `#if` can even count as new once somebody has fixed the whitespace of its file. Then run
`betterernet start --update`.

### SARIF reports

Many tools write reports in the format SARIF 2.1. Every result in it is an issue, except for suppressed ones, such as
those of `#pragma warning disable`, and those that the report itself marks as fixed. Copies of a result count once.

```json
"Security": { "type": "sarif", "report": "analysis.sarif", "levels": ["error"] }
```

```csharp
BettererSarifTest.Create("Security", "analysis.sarif", levels: ["error"])
```

`levels` defaults to `warning` and `error`. There are also `note` and `none`. The C# compiler writes an older format,
unless you ask for `<ErrorLog>analysis.sarif,version=2.1</ErrorLog>`.

### Architecture

Every type that breaks a rule is an issue. A rule that selects no types fails, because somebody may have renamed a
namespace. Only rules about slices are not checked for that. This needs the package `BettererNet.NetArchTest`, which
uses `NetArchTest.eNhancedEdition`. If your project has the original `NetArchTest.Rules`, remove it, because both have
the same namespace. In your rules, `HaveDependencyOn` is called `HaveDependencyOnAny` then.

```csharp
BettererArchTest.Create("Domain does not know the database", () => Types.InAssembly(typeof(Order).Assembly)
    .That().ResideInNamespace("App.Domain")
    .ShouldNot().HaveDependencyOnAny("App.Database")
    .GetResult())
```

### Syntax

This finds C# code by its syntax, where a regular expression is too coarse. Every node that matches is an issue, also a
directive such as `#pragma`, or a part of a documentation comment. This needs the package `BettererNet.Roslyn`. It knows
C# 15. For the syntax of a newer version, also add the newest `Microsoft.CodeAnalysis.CSharp`, or such code is misread.
If NuGet reports `NU1107` or `NU1608`, another package needs an older version of the compiler. Add the newest version of
that one, such as `Microsoft.CodeAnalysis.CSharp.Workspaces`. It is not enough to add `Microsoft.CodeAnalysis.Common`,
as NuGet suggests.

```csharp
using Microsoft.CodeAnalysis.CSharp.Syntax;

BettererRoslynTest.Create("No goto", ["src/**/*.cs"], node => node is GotoStatementSyntax)
```

For your own analyzers, add them to the projects and use a [build test](#build-warnings).

## Your own tests

`BettererTest` takes a function that returns a number, names, or issues:

```csharp
new BettererTest("Projects without tests", _ => FindProjectsWithoutTests()) // IEnumerable<string>

new BettererTest("Size of the installer in MB", context => new FileInfo(context.GetFullPath("setup.exe")).Length / 1e6)
{
    Tolerance = 0.5,
}

new BettererTest("No long files", context =>
    from file in context.FindFiles(["src/**/*.cs"])
    let lines = File.ReadLines(file).Count()
    where lines > 500
    select new BettererIssue("Longer than 500 lines") { File = file })
```

- The `context` knows where relative paths start: `context.GetFullPath(...)`. `context.FindFiles(...)` finds files, and
  fails if there are none.
- Always write a lambda, such as `_ => CountTodos()`, or `async _ => await CountOpenBugsAsync()` for asynchronous work.
  The name of the method alone does not fit.
- An issue has a message, and optionally `File`, `Line`, `Column`, `Rule` and `Level`. The file, the rule and the message
  tell issues apart. So leave out of the message what can change, such as the name of the file. Otherwise, every change is
  a new issue. The current number of lines can only be there together with a `Rule`, and then it
  [must not get worse](#how-it-works).

## When a run fails

| Shown as | Meaning | Recorded |
|---|---|---|
| `new` | Nothing was recorded for this test yet. | yes |
| `better` | There are fewer issues, or a number improved. | yes |
| `same` | Nothing changed, except for where the issues are. | if a file has a new name |
| `complete` | The goal is met. | if it is new or better, or a file has a new name |
| `updated` | It is worse, but `--update` accepts that. | yes |
| `worse` | **Fails.** There is a new issue, the number got worse, or it is over budget. | |
| `expired` | **Fails.** The goal is not met, but the deadline is over. | if it is new or better |
| `failed` | **Fails.** The test could not do its work. | |
| `skipped` | The test was left out. | |

`betterernet ci`, and a test project on a CI system, only read the results file. They also fail if it is out of date:
something is new or better there, and nobody has committed that. Run `betterernet start`, or your tests, and commit the
file. `betterernet precommit` in a [git hook](https://git-scm.com/docs/githooks) does that for you. It looks at the files
on the disk, so put aside what you leave out of the commit: `git stash --keep-index -u`.

## The results file

`.betterer.results` belongs in the repository. The same results always give the same text, and each issue has its own
line, so changes are easy to review:

```json
{
  "version": "3",
  "results": {
    "Domain does not know the database": [
      "App.Domain.Order"
    ],
    "Nullable warnings": {
      "src/Orders/Order.cs": [
        { "line": 14, "column": 20, "rule": "CS8603", "message": "Possible null reference return." }
      ]
    },
    "Public types": 120
  }
}
```

A run only changes the file if something is new or better, or if one of your files has a new name. So the recorded lines
can be older than your code. That does not matter for the comparison. `--update` brings them up to date.

If you rename a test, rename its entry in the file, too, or its issues are new. If you delete a test, its entry stays
until you run `betterernet start --update` without a `--filter`. As long as there is such an entry, `betterernet start`
and `betterernet ci` mention it, but they do not fail, and `betterernet results` marks it with `(no test)`. In a test
project, delete the entry by hand, because a test does not know the others there. If you delete the last test, delete the
whole file, because a run without any test is an error.

So each configuration needs a results file of its own. Otherwise, it takes the results of other tests for leftovers.

`betterernet results` shows where to start:

```
  - Nullable warnings (owner: @platform): 39 issue(s) across 5 file(s), budget: 50
      Most frequent:
        16  CS8618
        14  CS8602: Dereference of a possibly null reference.
         9  CS8603: Possible null reference return.
      Most affected:
        35  src
        27    Shop.Data
        16      Entities
         9        Order.cs
         7        Customer.cs
        11      OrderRepository.cs
         8    Shop.Web/Controllers/CartController.cs
         4  tests/Shop.Tests/CartTests.cs
```

A folder counts everything in it. A rule comes with its message if that is the same for all of its issues.

Git knows how the numbers changed over time:

```bash
for commit in $(git log --reverse --format=%h -- .betterer.results); do
  git show -s --format='%n%as %s' $commit
  betterernet results --results <(git show $commit:.betterer.results) | grep '^  - '
done
```

## Merging branches

Two branches that both change the results file can conflict. `betterernet merge <base> <ours> <theirs>` applies what both
fixed and added since they parted, and writes the result to `<ours>`. Let git do that by itself. In the directory of the
`betterer.json` or of the test project, run:

```bash
betterernet init --automerge
```

This adds the results file to `.gitattributes`, which you commit, and tells git in your clone to merge with this command.
Everybody else has to run it once, too. If a test project sets a `ResultsPath`, name that file with `--results`.

Git starts the command as you did, so with a tool manifest that is `dotnet betterernet init --automerge`, and with a
script `dotnet betterer.cs -- init --automerge`.

For a conflict that is already there, run `git checkout -m .betterer.results` after that, and `git add` the file.

- Of two numbers, the one that is further from the base wins, or the base if they moved in opposite directions.
- Without a base, `betterernet merge <ours> <theirs>` keeps the issues that both have, and the smaller number.
- If one branch renamed a file, what the other one fixed or added in it counts for the new name. Of several equal issues
  in a file, the closest line decides which one a branch fixed. Both can be wrong if several files or issues look the
  same. Then `betterernet ci` fails on the merged branch, and `betterernet start --update` corrects the file.

## Reports

| Reporter | What it writes |
|---|---|
| `console` | A line for each test, and why it failed. This is the default. |
| `github` | A line for each test, an error at the place of each new issue, which GitHub Actions shows in the pull request, and a summary on the page of the run. |
| `azure` | The same for Azure Pipelines. The summary is in the tab *Extensions* of the run. |
| `silent` | Nothing. |

```yaml
- run: betterernet ci --reporter github
```

```yaml
- script: betterernet ci --reporter azure
```

There are also reports in files, together with any reporter:

- `--markdown <path>` writes a summary, for example for a comment on a pull request.
- `--sarif <path>` writes all current issues in the format SARIF 2.1, for example for GitHub Code Scanning. Those without
  a file, such as types that break a rule of the architecture, are not in it, because GitHub rejects them. The paths
  start at the root of the repository. If a test could not do its work, the report says `"executionSuccessful": false`.

## Questions

**A test fails on a new clone, although nobody changed anything.** Usually the results depend on the machine, such as on
the version of the SDK. Pin it with a `global.json`. The messages in a report can also be in the language of the
machine. For English ones, set `<PreferredUILang>en-US</PreferredUILang>` in the projects with an `ErrorLog`. On Linux,
run `dotnet format` with the environment variable `LC_ALL=en_US.UTF-8`. Elsewhere, it uses the language of the system.
A [build test](#build-warnings) always reports in English.

**A warning comes and goes, although nobody changed the code.** The rule `CA2000` does not find the same in every build.
It is off by default, but `<AnalysisMode>All</AnalysisMode>` switches it on. Switch it off again in your `.editorconfig`,
with `dotnet_diagnostic.CA2000.severity = none`. Do the same with any other rule that behaves like that.

**`betterernet ci` fails although nothing got worse.** The results file is out of date: something is better or new, and
nobody has committed that. Run `betterernet start` and commit the file.

**How do I accept something that got worse?** `betterernet start --update`, with `--filter` if it is only about one test.
In a test project, set the environment variable `BETTERER_UPDATE=1`. The change of the results file shows in the pull
request what was accepted.

**Command line or test project?** Both use the same engine. A test project fits rules for the architecture, because it
already references your code. The command line fits build warnings, patterns and reports.
