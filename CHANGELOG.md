# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **Tests that do not exist any more:** if you rename or delete a test, its old result stays in the results file. Now
  `betterernet start` and `betterernet ci` mention that, without failing, and `betterernet results` marks the result.
  `betterernet start --update` removes it. So give each configuration a results file of its own, if several share one.

## [0.6.2-alpha] - 2027-01-01

This version fixes merging with a local tool whose manifest is not at the top of the repository. To upgrade from 0.6.1,
just update the tool and the packages. The API and the results file are the same.

### Added

- **Rules for a build test alone:** a project can ask for the property `BettererReports` to switch on rules only in the
  build of BettererNet. The [documentation](DOCUMENTATION.md#build-warnings) shows how.

### Changed

- **Log of CI systems:** with `--reporter github` and `--reporter azure`, the log has a line for each test and one with
  the result, as on the console. Until now, it was empty if everything was fine.

### Fixed

- **Merging with a local tool:** `dotnet betterernet init --automerge` only worked if the tool manifest was at the top
  of the repository. Otherwise, git did not find the tool, and left a conflict. Run the command again in such a folder.
- **Scripts with special characters in their path:** after `init --automerge`, git could not start a script with a
  character such as `$` or `&` in its path, because a shell gave it a meaning. It could even run a part of the name as a
  command. Run `init --automerge` again with such a script.

## [0.6.1-alpha] - 2026-12-31

This version fixes two kinds of wrong results. To upgrade from 0.6.0, just update the tool and the packages. The API and
the results file are the same. A build test can fail after that, because one of its rules could never find anything. The
message says which one, and why.

### Fixed

- **Numbers in messages:** some analyzers report what they measured, such as the complexity of a method, or the line of
  other code. Until now, every change of such a number made a new issue. Now a better number is progress, a worse one is
  still a new issue, and the line of other code does not matter.
- **Rules that find nothing by mistake:** a build test fails now if one of its `diagnostics` is off in every project, or
  if no analyzer knows it, for example because of a typo. It also fails if it looks for nullable warnings and no project
  enables them. Until now, the result was 0 in all these cases, which looked perfect.

## [0.6.0-alpha] - 2026-12-31

You can move and rename files now, and their issues stay known. To upgrade from 0.5, just update the tool and the
packages. The API and the results file are the same.

### Changed

- **Renamed files:** if you move or rename a file, its issues are not new any more. `betterernet start` records the new
  name, but `betterernet ci` also passes without that. `betterernet merge` applies what one branch fixed in a file that
  the other one renamed. The [documentation](DOCUMENTATION.md#how-it-works) says how a file is recognized.
- **Upper and lower case** do not matter any more when names of files are compared. After somebody changed only that, a
  folder can keep its old name on some Windows machines, and all of its issues were new there.

## [0.5.0-alpha] - 2026-12-30

The command line and the test projects use the same engine now, there is one way to write a test, and tests in C# run
in a script without a project. For that, most of the API and the format of the results changed.

### Upgrading from 0.4

1. Get `betterernet ci`, or your tests, to pass with the old version. The new one takes over what is recorded then. A CI
   system that always installs the newest version has the new one already. Install
   `--version 0.4.0-alpha --allow-downgrade` there until you upgrade.
2. Update the tool (`dotnet tool update --global BettererNet.Cli --prerelease`) and the packages at the same time, on
   every machine and on the CI system. Version 0.4 can neither read nor merge the new results file. It says
   `An element of type 'String' cannot be converted to a 'System.Int32'`, or, after step 4, `unknown key 'goal'`. In a
   [tool manifest](https://learn.microsoft.com/dotnet/core/tools/local-tools-how-to-use), everybody has the same version.
   Leave out `--global` then. The command is `dotnet betterernet`, also in git hooks and CI scripts.
3. Replace `BettererNet.Xunit`, `.NUnit`, `.MSTest`, `.TUnit`, `.Regex`, `.Coverage`, `.Format` and `.Sarif` by
   `BettererNet.Core`, and remove `BettererNet.Roslyn.MSBuild`.
4. In `betterer.json`, write `"goal": 0` instead of `"goalZero": true`, and `"directory"` instead of `"baseDirectory"`.
   On the command line, leave out `--cache`, `--history` and `--workers`, and write `--reporter silent` instead of
   `--silent`.
5. In C#, change the tests as in the table below.
6. Run `betterernet start --update` once, or your tests with `BETTERER_UPDATE=1`, and commit the results file. Until then,
   known issues can count as new. The numbers should be about the same as before. The lists below say what counts
   differently now. The entries of tests that you moved or split stay in the old file, so delete them.
7. If git merges the results file for you, run `betterernet init --automerge` again in every clone, on a branch that has
   the new version. If a merge stopped at that file because of the old version, run `git checkout -m .betterer.results`
   after that, and `git add` it. After every merge with a branch that still had the old version, do step 6 again,
   because its paths and messages are the old ones.

| Version 0.4 | Now |
|---|---|
| `new Betterer("name", resultsPath)` | `new Betterer { ResultsPath = resultsPath }`. A relative path starts in the directory of the test project now, not in the build output. |
| `AssertAsync(new BettererResult { FailingTypeNames = names })` | `AssertAsync(new BettererTest("File.Method", _ => names))`. The names of the file and the method were the default, so your results stay valid with them. |
| `BettererAssertions.FindProjectDirectory()` | Paths start there anyway. In a test of your own, `context.GetFullPath("...")` does it. |
| `BettererCountTest.Create("name", CountTodos, goal: 0)` | `new BettererTest("name", _ => CountTodos()) { Goal = 0 }` |
| `BettererFileTest.Create("name", () => fileIssues)` | `new BettererTest("name", context => issues)`, where each issue is a `BettererIssue` |
| `new BettererTest<T>(...)` with a constraint | A number, with `BiggerIsBetter` or `Tolerance`, or issues. Instead of a dictionary, one test for each key. |
| `goal: ..., deadline: ...` and `.WithOwnership(...)` | `with { Goal = 0, Deadline = new(2027, 6, 30), Owner = "@platform", Budget = 50 }` |
| `baseDirectory: ...` | Paths start in the directory of the test project or script. `BettererRegexTest` and `BettererRoslynTest` have a `directory` to search. |
| `BettererRoslynTest.SyntaxQuery(name, files, ...)` | `BettererRoslynTest.Create(name, ["**/*.cs"], ..., directory: "../../src")` |
| `BettererNullableTest.Create(name, project)` | `BettererBuildTest.Create(name, project, ["nullable"]) with { Goal = 0 }`. It belongs in a script or, as `"type": "build"`, in a `betterer.json`, because it cannot run inside of `dotnet test`. |
| `BettererProjectTest.FromProject(...)` and `.FromSolution(...)`, `BettererRoslynTest.Analyzers(...)` and `.Diagnostics(...)` | Also `BettererBuildTest.Create(...)` |
| `IBettererSuiteProvider`, `--config My.dll` | [A script](DOCUMENTATION.md#scripts). In the directory in which you ran `betterernet`, the paths in your code and the place of the results file stay the same. |

### Added

- [Scripts](DOCUMENTATION.md#scripts): `BettererCli.RunAsync(args, tests)` is the whole command line for tests in C#. It
  replaces compiled configurations, which needed a project, an interface and special build settings.
- `goal`, `deadline` and `skip` for every test in `betterer.json`. A goal can be any whole number.
- `BiggerIsBetter` and `Tolerance` for tests that measure a number.
- `*` in the `diagnostics` of a format test, such as `IDE*`. It used to match nothing.
- `--help`, `--version` and `--option=value`. An option that a command does not know is an error instead of being ignored.
- The console shows each test as soon as it is finished, and how its number changed, such as `214 -> 215`.

### Changed

- **Results file:** version 3 has one short line for each issue, with its rule and without a hash. It reads version 2.
- **Test projects:** on a CI system, the results file is only read, as by `betterernet ci`. Progress that is not
  committed fails there. It used to pass, and the next branch could add the issues again.
- **Test projects:** a failure lists the new issues, or both numbers. Two tests with the same name are an error instead of
  overwriting each other's results.
- **Build:** the test needs at least SDK 7.0.400, so a `global.json` must not pin an older one.
- **Recorded paths:** they start in the directory of the `betterer.json`, of the script or of the test project. Before,
  they started in the `baseDirectory` of the test. In C#, its default was the directory of the report, of the project or
  of the solution, and otherwise the current directory.
- **Coverage:** paths start in the directory of the `betterer.json` or of the test project, wherever a report from the
  same machine says. With coverlet they used to move as soon as a second project was covered, so every recorded line
  counted as new. Generated code in `obj` does not count any more.
- **Architecture:** a rule that selects no types fails. After somebody renamed a namespace, all issues seemed to be fixed.
- **Regular expressions:** the folders `bin`, `obj` and `.git` and files with the name `.betterer.results` are never
  searched. A list of `excludes` used to bring `bin` and `obj` back, so the result depended on the last build. In C#,
  they were searched by default.
- **Syntax:** `BettererRoslynTest` also sees directives and documentation comments. It knows C# 15 now. Before, it took
  the new kinds of types for something else, without a word. It needs `Microsoft.CodeAnalysis.CSharp` 5.12.0 for that,
  so update other packages of the compiler in the same project, too, such as `Microsoft.CodeAnalysis.CSharp.Workspaces`.
- **SARIF export:** results have the rule and the level of the compiler or analyzer, and the name of the test is a tag. So
  GitHub Code Scanning closes its alerts and opens new ones, once. The rules have descriptions, which it shows next to them.
- **Globs:** one that names a folder or a file, such as `src/**/*.cs`, has to match something. All issues of a renamed
  folder used to count as fixed. A glob with `..` is an error, because `excludes` had no effect there. Use `directory`.
- **`betterer.json`:** empty texts, an empty list of `diagnostics` or `levels`, negative numbers and `\b` in a pattern are
  errors. In JSON, `\b` is a backspace, so such a pattern found nothing. For the end of a word, write `\\b`.
- **`diagnostics`:** a word in lower case is an error, except for `nullable`. Write `WHITESPACE` instead of `whitespace`.
- **Names:** the same name counts once, such as `Program` in two assemblies. If a test returns the full path of a file,
  the relative one is recorded, because the full one is different on every machine.
- `--update` records everything as it is now, also the current lines of known issues.
- `watch` reacts to all files instead of only `*.cs`, reads `betterer.json` again, and goes on after an error.
- `precommit` and `init --automerge` fail if git does.
- `merge` fails if a file does not exist, instead of taking it for an empty one.
- `init` does not create a `betterer.json` next to a `betterer.jsonc`. `init --automerge` creates none at all, and only
  tells git how to merge.

### Fixed

- **Build:** the test read an outdated report after an `.editorconfig` or a `Directory.Build.props` was deleted, for example
  by a change of the branch, and after a file was saved during the build. An interrupted build broke all later runs. If a
  project was built twice with different settings, the warnings of one build were missing.
- **Build:** in a WPF project, warnings without a location counted as new in every run.
- **Format:** in a project with several target frameworks or with `EnforceCodeStyleInBuild`, findings of analyzers counted
  several times. The messages about whitespace depended on the line endings of the machine, and those of analyzers
  contained the severity. Both are shorter now, so these issues count as new until step 6 of the guide.
- **SARIF:** a report counted as clean if it says that the tool failed, or if it contains no run. Results that the report
  itself marks as fixed counted, too, and so did copies of a result and checks that did not fail, such as those with
  `"kind": "pass"`. The text of a message was missing if the report names it by its ID.
- A typo in the `levels` of a SARIF test, or one such as `nulable` in a list of `diagnostics`, matched nothing, so `start`
  reported an improvement and emptied the results.
- `--strict` had no effect.
- A merge brought back the entry of a test that one of the branches had deleted.
- An exception in the goal or the constraint of a test aborted the whole run.
- The Markdown report and the summaries on GitHub and Azure did not say why a test failed if it was over budget, too late,
  or unable to run. No report named new types that break a rule of the architecture.
- A budget ignored decimals, so 99.5 passed a budget of 10.
- After its deadline, a test wrote the results file again although nothing had changed.
- A first result of 0 needed `allowFirstFailure`.
- Several processes can share a results file, such as the target frameworks of a test project.
- SARIF results without a location were ignored, and so were those that name their file by its index in the report.
- `ignoreCase` and `--filter` depended on the language of the machine: in Turkish, `title` did not match `TITLE`.
- A report that cannot be written is an error message instead of a crash.
- `betterernet init --automerge` always registered `.betterer.results`, even if `betterer.json` names another file, and
  always the command `betterernet`, which git does not find if the tool is in a tool manifest.
- In a linked worktree, `precommit` added the results file at the wrong path if the hook had changed the directory.

### Removed

- The packages `BettererNet.Xunit`, `BettererNet.NUnit`, `BettererNet.MSTest`, `BettererNet.TUnit`, `BettererNet.Regex`,
  `BettererNet.Coverage`, `BettererNet.Format` and `BettererNet.Sarif`. All of it is in `BettererNet.Core`.
- The package `BettererNet.Roslyn.MSBuild` and `BettererRoslynTest.Analyzers`. There were three ways to track warnings,
  and only the build test sees what the real build reports.
- `--cache` and `--cache-path`. A cached run could hide a regression, because it did not notice changes in project files
  and referenced projects.
- `--history`. Git already knows [how the numbers changed](DOCUMENTATION.md#the-results-file).
- `--workers`. Tests run one after the other. The build tests are the slow ones, and they share a build.
- `matchTimeout` of the regex test. A pattern that needs more than two seconds for a match fails.
- Interfaces, constraints and serializers for own types of results, own reporters, and results files of version 1.

## [0.4.0-alpha] - 2026-12-24

### Added

- `betterernet results` shows where to start: the most frequent rules of each test, and the folders and files
  with the most issues. It also names the owner and the budget of a test, and `--filter` selects tests.
- `--reporter azure` reports to Azure Pipelines: every new issue is an error with its file and line, and the
  tab "Extensions" of the run shows a summary.
- `IBettererTest` has the optional members `Owner` and `Budget`.
- `BettererFileIssues` and `BettererRunSummary` have a `BaseDirectory`, the directory that the paths start at.
  Reporters use it to find the files.

### Changed

- The step summary of `--reporter github` also lists the new issues.

### Fixed

- `--reporter github` puts new issues on the right line of a pull request if the paths in the results do not
  start at the root of the repository, for example because `betterer.json` is in a subdirectory.
- `--reporter github` writes UTF-8 on Windows too. Before, characters such as `ü` in a path or a message could
  arrive damaged.
- `--reporter github` says when a test exceeds its budget or misses its deadline. Before, it only said that the
  test got worse or expired.
- `--sarif` writes paths that GitHub Code Scanning finds: they start at the root of the repository, and special
  characters such as spaces are escaped. It also has the current lines if you use `--cache`, because it now
  runs every test.
- SARIF tests understand escaped characters in relative paths: `My%20App/A.cs` is `My App/A.cs`. If your results
  file contains such paths, run `betterernet start --update` once.
- Reports show both the owner and the budget if `WithOwnership` is called once for each. Before, they left out
  what the first call had set.

## [0.3.0-alpha] - 2026-12-24

### Added

- Build tests track the warnings of the compiler and the analyzers for a whole solution: `"type": "build"`
  in `betterer.json`, or `BettererBuildTest` in `BettererNet.Sarif`. They run `dotnet build` themselves, so no
  project has to write a report. `diagnostics` selects rules, also ones that are only suggestions, and
  `"diagnostics": ["nullable"]` covers the adoption of nullable reference types.

### Fixed

- `betterernet` also starts where only a newer version of .NET is installed, such as .NET 11. Before, it
  asked to install .NET 10.
- `betterernet watch` no longer starts a run when a build writes files to `bin` or `obj`.
- The examples for architecture tests in the README and the documentation compile again. Since 0.2.0-alpha,
  `HaveDependencyOn` is called `HaveDependencyOnAny`.

## [0.2.1-alpha] - 2026-12-22

### Fixed

- `.betterer.results` has the same line endings on Windows as on Linux. Before, the merge driver on Windows
  committed CRLF, and the next change from Linux touched every line.
- Regex tests give the same results for files with CRLF and LF. Before, `$` did not match at the end of a
  line with CRLF, so a baseline from Linux did not fit on Windows. A test with such a pattern can now report
  issues on Windows that it missed before; accept them once with `betterernet start --update`. A pattern that
  asks for a carriage return, such as `\r\n`, still sees the file as it is.
- `--cache` ignores the cache of another version. Before, `ci` could stay green after an update although the
  new version finds more.

## [0.2.0-alpha] - 2026-12-22

### Changed

- **Breaking:** file tests (regex, coverage, SARIF, dotnet-format, Roslyn) fail on every new issue, even if
  others were fixed at the same time. Moving or renaming a file makes its issues new; accept them with
  `betterernet start --update`.
- **Breaking:** the test-framework adapters store a `BettererResult` under file and method
  (`OrderTests.NoNewIssues`) instead of the method alone, which collided between classes. Rename the keys
  in `.betterer.results`, or pass `testName`.
- **Breaking:** SARIF, dotnet-format and Roslyn tests store absolute paths relative to a base directory, so
  that the results file fits every machine. Record such a baseline once more with `--update`.
- **Breaking:** the xUnit and MSTest adapters throw a `BettererAssertionException` and no longer depend on
  the framework, so they also work with xUnit v3 and MSTest 3. The NUnit adapter needs NUnit 3.10 or later.
- **Breaking:** `BettererNet.NetArchTest` uses the maintained fork `NetArchTest.eNhancedEdition`. Remove a
  direct reference to `NetArchTest.Rules`, which defines the same types. Nested types are stored as
  `Outer+Nested` instead of `Outer/Nested`; accept them once with `BETTERER_UPDATE=1`. `FailingTypes` now
  returns `IType`; its `ReflectionType.FullName` is the name that `FullName` used to be.
- **Breaking:** unknown keys and wrong types in `betterer.json` are errors, and without a `results` key the
  results file is the one beside `betterer.json`, not the one in the current directory.
- **Breaking:** the CLI exits with 2 instead of 0 when there is no config or no test to run.
- Compiled configs have to be rebuilt for this version.

### Added

- A JSON schema for `betterer.json`; `betterernet init` refers to it.

### Fixed

- A regression fails even if the goal is still met, and a test that met its goal no longer fails `ci`
  forever. `ci` now names the tests whose results file is out of date.
- `betterernet init` recommends `start`, which records the first baseline, instead of `ci`, which fails
  without one.
- A missing result no longer passes for a clean one: reports in another format, a pattern that matches no
  file, a crashing analyzer and a project without `dotnet restore` fail the run. Failed tests leave a gap in
  the `--history` trend and mark the `--sarif` report as unsuccessful.
- `betterernet merge` uses the common base, so moved or re-indented issues, fixes that reached both branches
  and tests where bigger is better are merged correctly.
- Of several equal issues in a file, the reports name the new one instead of the last one.
- `--cache` notices a changed config or baseline, and `--workers` speeds up the built-in tests.
- `BettererNet.Roslyn.MSBuild` works when consumed from NuGet, and compiled configs can use it as well as
  `BettererNet.Roslyn` and `BettererNet.NetArchTest`.
- The nullable preset sees warnings that the project treats as errors and ignores unrelated ones; a
  multi-targeted project in a solution is counted once.
- SARIF import skips suppressed results and applies the default level of a rule.
- Adapters: a clean result is recorded, so the next regression fails; an expired test keeps its progress and
  names its deadline; the results file is found with the SDK's artifacts output layout.
- A damaged results file, an invalid `--filter`, duplicate test names and a baseline that does not fit the
  test are reported without a stack trace; a damaged cache is ignored.

## [0.1.0-alpha] - 2026-07-20

First public alpha. Functional parity with [betterer](https://github.com/phenomnomnominal/betterer)'s
core, plus .NET-native extensions.

### Added

- **Core engine** — records an accepted baseline of issues in a single, diff-friendly,
  deterministically-sorted `.betterer.results` file: new issues fail, fixed issues ratchet the
  baseline down and lock in.
- **`betterernet` global tool** (`dotnet tool install -g BettererNet.Cli`) with `init`, `start`,
  `ci`, `watch`, `precommit`, `results`, and `merge` (a git merge driver for the results file).
- **Declarative `betterer.json`** — run regex / coverage / SARIF / dotnet-format tests with no
  compiled config; auto-detected by the CLI. Regex tests skip `bin`/`obj` by default.
- **Integrations** — Regex, Coverage (Cobertura), SARIF, dotnet-format, Roslyn (compiler
  diagnostics, analyzers, syntax queries), Roslyn MSBuild-workspace loading, and NetArchTest.
- **Reporters** — console (surfaces the specific new issues by `file:line`), GitHub Actions
  annotations, SARIF, markdown (PR comment), and a trend/history report.
- **Test-framework adapters** — xUnit, NUnit, MSTest, and TUnit.
- **Large-team features** — per-test ownership and issue budgets, goals and deadlines,
  content-based caching (`--cache`), and a nullable-reference-type adoption preset.
- **Packaging** — 13 NuGet packages with shared metadata (MIT, README, repository links).

[Unreleased]: https://github.com/timonkrebs/BettererNet/compare/51cf89c...HEAD
[0.6.2-alpha]: https://github.com/timonkrebs/BettererNet/compare/a6ed091...51cf89c
[0.6.1-alpha]: https://github.com/timonkrebs/BettererNet/compare/a28b342...a6ed091
[0.6.0-alpha]: https://github.com/timonkrebs/BettererNet/compare/b79fdc3...a28b342
[0.5.0-alpha]: https://github.com/timonkrebs/BettererNet/compare/62aa0a0...b79fdc3
[0.4.0-alpha]: https://github.com/timonkrebs/BettererNet/compare/e8b58fc...62aa0a0
[0.3.0-alpha]: https://github.com/timonkrebs/BettererNet/compare/1df6bb7...e8b58fc
[0.2.1-alpha]: https://github.com/timonkrebs/BettererNet/compare/865a68e...1df6bb7
[0.2.0-alpha]: https://github.com/timonkrebs/BettererNet/compare/c5c4ab8...865a68e
[0.1.0-alpha]: https://github.com/timonkrebs/BettererNet/tree/c5c4ab8
