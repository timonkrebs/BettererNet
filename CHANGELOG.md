# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Fixed

- In a test framework, a test is judged by the same engine as on the command line. On a CI system the results file
  is only read, so an improvement that is not committed fails there. It used to pass, and the next branch could add
  the issues again. **Upgrade:** if a test fails on CI for that reason, run the tests on your machine and commit
  `.betterer.results`.
- A failing assertion lists the new issues, or both numbers. Two tests with the same name are an error instead of
  overwriting each other's baseline, and tests that run in parallel are measured at the same time. Several processes
  can share a results file, such as the target frameworks of a project, which `dotnet test` runs in parallel.
- A first result of 0 needs no `allowFirstFailure`.
- The paths of a coverage test start at the directory of `betterer.json`, or at the new parameter `baseDirectory`.
  They used to start wherever the report said. With coverlet that place moved as soon as a second project was
  covered, so every recorded line counted as new. A report with a single covered file, and every report of
  Microsoft's collector, recorded the full path on the machine. **Upgrade:** run `betterernet start --update` once
  if the paths in your baseline change.
- A typo in the `levels` of a SARIF test is an error. It used to match nothing, so `start` reported an improvement
  and emptied the baseline.
- An exception in a goal or constraint fails only its own test. It used to abort the run before the other results
  were recorded.

### Removed

- `BettererAssertions`. The class `Betterer` is in `BettererNet.Core` and works with every test framework, because it
  throws a `BettererAssertionException`. `FindProjectDirectory` is `BettererProjectDirectory.Find` now.
- The package `BettererNet.Roslyn.MSBuild` and `BettererRoslynTest.Diagnostics`. There were three ways to track
  compiler warnings, and only the build test sees the real build. **Upgrade:** use `BettererBuildTest`, or
  `"type": "build"` in `betterer.json`, with `"diagnostics": ["nullable"]` for nullable reference types.
- `--history`. It kept a second copy of what git already knows, added a row per run, and conflicted when two
  branches ran it.
- Results files of format 1, which no released version wrote. A file of a newer format is an error now, instead of
  being read as if it were the current one and overwritten.
- `--cache` and `--cache-path`. A cached run could hide a regression: for a project test it did not notice changes
  in the project file or in referenced projects. It saved about half a second on 4,000 files.

### Changed

- The rules in the report of `--sarif` have descriptions, which GitHub Code Scanning shows next to the issues.

### Fixed

- `--strict` has an effect: regressions are never accepted, even with `--update`. Before, the option was ignored.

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

[Unreleased]: https://github.com/timonkrebs/BettererNet/compare/62aa0a0...HEAD
[0.4.0-alpha]: https://github.com/timonkrebs/BettererNet/compare/e8b58fc...62aa0a0
[0.3.0-alpha]: https://github.com/timonkrebs/BettererNet/compare/1df6bb7...e8b58fc
[0.2.1-alpha]: https://github.com/timonkrebs/BettererNet/compare/865a68e...1df6bb7
[0.2.0-alpha]: https://github.com/timonkrebs/BettererNet/compare/c5c4ab8...865a68e
[0.1.0-alpha]: https://github.com/timonkrebs/BettererNet/tree/c5c4ab8
