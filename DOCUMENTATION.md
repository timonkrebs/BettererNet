# BettererNet — User Documentation

BettererNet tracks the *amount* of something undesirable in your codebase (architecture
violations, analyzer warnings, uncovered lines, banned patterns, …), records it as a **baseline**,
and then **fails when it gets worse** while **locking in every improvement**. It's the .NET
counterpart of [`betterer`](https://github.com/phenomnomnominal/betterer).

> Status: alpha. The packages are on [nuget.org](https://www.nuget.org/packages?q=BettererNet&prerel=true)
> and need `--prerelease` to install. APIs and stored results may still change between versions; the
> [changelog](CHANGELOG.md) says what to do.

## Table of contents

1. [Core idea](#core-idea)
2. [Prerequisites & projects](#prerequisites--projects)
3. [Quick start (xUnit)](#quick-start-xunit)
4. [Run states](#run-states)
5. [Built-in test types](#built-in-test-types)
6. [Writing a custom test](#writing-a-custom-test)
7. [The results file](#the-results-file)
8. [Seeding a baseline](#seeding-a-baseline)
9. [The CLI](#the-cli)
10. [Merge & automerge](#merge--automerge)
11. [Reporters & CI](#reporters--ci)
12. [FAQ](#faq)

---

## Core idea

A Betterer test produces a value (usually a set of issues, or a count). On the first accepted run,
that value becomes the **baseline**, stored in a `.betterer.results` file you commit. On later runs:

- **worse than baseline** → the test **fails** (the baseline is not changed);
- **better than baseline** → the test **passes** and the baseline **ratchets down** to the new value;
- **same** → passes, nothing is written.

This lets a large team agree "no new violations of X, and chip away at the existing ones" and have
it enforced automatically — without a long-lived branch.

## Prerequisites & projects

- **.NET SDK 10.0** or newer.

| Project | Purpose |
|---|---|
| `BettererNet.Core` | The engine: tests, constraints, goals, results file, runner. |
| `BettererNet.Xunit` | Assert against the baseline from xUnit tests (`dotnet test`). |
| `BettererNet.NUnit` | The same `new Betterer().AssertAsync(...)` API, for NUnit tests. |
| `BettererNet.MSTest` | The same, for MSTest tests. |
| `BettererNet.TUnit` | The same, for TUnit tests (Microsoft.Testing.Platform). |
| `BettererNet.Cli` | The `betterernet` tool (`init`/`start`/`ci`/`watch`/`precommit`/`results`/`merge`). |
| `BettererNet.Regex` | `BettererRegexTest` — count regex matches across files. |
| `BettererNet.Roslyn` | `BettererRoslynTest` — compiler diagnostics, analyzers, syntax queries. |
| `BettererNet.Roslyn.MSBuild` | `BettererProjectTest` — analyse a real `.csproj`/`.sln` via MSBuildWorkspace; `BettererNullableTest` — nullable-adoption preset. |
| `BettererNet.Coverage` | `BettererCoverageTest` — uncovered lines from a Cobertura report. |
| `BettererNet.NetArchTest` | `BettererArchTest` — wrap a NetArchTest ([eNhancedEdition](https://github.com/NeVeSpl/NetArchTest.eNhancedEdition)) rule. |
| `BettererNet.Sarif` | `BettererBuildTest` — track the warnings of a whole solution; `BettererSarifTest` — import any SARIF report. |
| `BettererNet.Format` | `BettererFormatTest` — track a `dotnet format` report (whitespace/imports/style). |

All test types live in the `BettererNet` namespace.

## Quick start (xUnit)

Add `BettererNet.Xunit` and the integration package you need to your test project, then assert against
the baseline:

```bash
dotnet add package BettererNet.Xunit --prerelease
dotnet add package BettererNet.NetArchTest --prerelease
```

```csharp
using BettererNet;
using NetArchTest.Rules;
using Xunit;

public class ArchitectureTests
{
    private static readonly System.Reflection.Assembly Target = typeof(MyMarker).Assembly;

    [Fact]
    public async Task InterfacesStartWithI()
    {
        await new Betterer().AssertAsync(BettererArchTest.Create("InterfacesStartWithI", () =>
            Types.InAssembly(Target).That().AreInterfaces()
                .Should().HaveNameStartingWith("I").GetResult()));
    }
}
```

`new Betterer()` stores results in `.betterer.results` in the test project directory. An engine test like
the one above is stored under its own name, a plain `BettererResult` under the **calling file and method**
(`ArchitectureTests.InterfacesStartWithI`). Override either with the constructor, e.g. to keep the
baseline when you rename a test:

```csharp
new Betterer(testName: "CustomName", resultsPath: "/path/to/.betterer.results")
```

There are two `AssertAsync` overloads:

- `AssertAsync(BettererResult result, bool allowFirstFailure = false)` — `BettererResult` carries a
  `List<string> FailingTypeNames`; new names fail, removed names ratchet down.
- `AssertAsync(IBettererTest test, bool allowFirstFailure = false)` — run any engine test
  (counting, file, regex, Roslyn, coverage, SARIF, custom). The test's own name is the key.

`allowFirstFailure: true` records the reported issues as the baseline on the first run instead of
failing.

A test that fails throws a `BettererAssertionException`, whose message lists the new issues. Results are stored by
name, so two assertions with the same name are an error.

On a CI system the results file is only read, exactly as by `betterernet ci`: a result that is better than the
committed one, or missing there, fails, because the progress would be lost otherwise. Run the tests on your machine
and commit the file. A CI system is recognized by the variables `CI`, `TF_BUILD`, `TEAMCITY_VERSION` and
`JENKINS_URL`.

## Run states

Every run resolves to one of these (surfaced on `BettererRunSummary.Status`):

| State | Meaning | Baseline | In a test framework |
|---|---|---|---|
| `New` | first run, no baseline | recorded (unless it fails first) | fails unless clean or `allowFirstFailure`/`BETTERER_UPDATE` |
| `Better` | improved | ratcheted down | passes |
| `Same` | unchanged | untouched | passes |
| `Worse` | regressed, even if the goal is still met | **unchanged** | **fails** |
| `Complete` | met its goal | recorded | passes |
| `Updated` | worse, but update was requested | overwritten | passes |
| `Skipped` | not run | untouched | passes |
| `Failed` | the test function threw | untouched | fails (rethrows) |
| `Expired` | deadline passed without meeting the goal | progress kept | fails |

## Built-in test types

Each factory returns an `IBettererTest` you pass to `AssertAsync` (xUnit) or return from a CLI
config (see [The CLI](#the-cli)). `goal` and `deadline` are optional on all of them.

Input that a test cannot use **fails the run** (`Failed`) rather than counting as zero issues: a report
that is missing, empty or in another format, a pattern that matches no file, an analyzer that crashes.

The results file is committed, so absolute paths are stored **relative to a base directory**. For SARIF
and `dotnet format` reports that is the report's own directory, for `BettererBuildTest` the one of the
project or solution, for `BettererRoslynTest` and `BettererRegexTest`, which also searches there, the
current one. In a test framework the current directory
is the build output, so pass another, e.g. `baseDirectory: BettererProjectDirectory.Find()`.

### Regex

Count matches of a pattern across globbed files — ban an API or burn down TODOs.

```csharp
BettererRegexTest.Create("NoConsoleWriteLine", @"Console\.WriteLine", new[] { "**/*.cs" },
    excludes: new[] { "**/obj/**", "**/bin/**" });
// signature: Create(name, pattern, includes, excludes?, baseDirectory?, options?, matchTimeout?, goal?, deadline?)
```

A file with CRLF, as git checks it out on Windows, is searched as if it had LF, so the same baseline fits
Windows and Linux. A pattern that asks for a carriage return, such as `\r\n`, sees the file as it is.

### Build warnings

Track what the compiler and the analyzers report for a whole solution — to adopt nullable reference types
or stricter analyzer rules step by step:

```json
{
  "tests": {
    "Nullable": { "type": "build", "project": "App.sln", "diagnostics": ["nullable"], "goalZero": true },
    "Warnings": { "type": "build", "project": "App.sln" }
  }
}
```

The test runs `dotnet build` and collects the results of all C# and Visual Basic projects. `project` is a
solution, a project or the directory that holds it; the default is the directory of `betterer.json`.
Without `diagnostics`, every warning counts. With it, the listed rules count **whatever their severity**, so
you can keep a rule at `suggestion` in `.editorconfig`: the normal build stays quiet, and new violations
still fail the test. `CA18*` stands for all rules that start like this, `nullable` for all warnings about
nullable reference types. The same in code:

```csharp
BettererBuildTest.Create("Nullable", "App.sln", diagnostics: ["nullable"], goal: BettererFileTest.NoIssues);
// signature: Create(name, projectPath, diagnostics?, configuration?, goal?, deadline?, baseDirectory?)
```

- **Where to start?** After the first run, `betterernet results` lists the most frequent rules and the folders
  with the most warnings ([example](#the-cli)).
- **It is a normal build in place.** Projects that did not change are not compiled again, and all build
  tests with the same project and `configuration` share one build. In CI, run `betterernet ci` before you
  build with the same `configuration`; the other way around, everything is compiled twice. The compiler
  can only write one report, so an `ErrorLog` that a project sets itself is not written by this build.
- **The build must succeed**, otherwise the run fails and shows the errors. A warning that
  `TreatWarningsAsErrors` turns into an error therefore cannot be tracked; make it a `suggestion`.
- **Every machine should use the same SDK**, because a newer one can report more. Pin it with a `global.json`.
- Files that come from NuGet packages are listed under `~/.nuget/packages`, wherever a machine keeps them.
- F# projects and the warnings of NuGet, MSBuild and the SDK (`NU…`, `MSB…`, `NETSDK…`) are not covered. If
  `dotnet build` cannot build a project, let its own build write a report and import that with [SARIF](#sarif).
- Do not use it inside `dotnet test` for the solution that is being tested, whose files are in use then.
  Run it with [the CLI](#the-cli).

### Roslyn (compiler diagnostics, analyzers, syntax queries)

```csharp
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Compiler diagnostics — adopt nullable reference types incrementally.
BettererRoslynTest.Diagnostics("Nullable", sourceFiles,
    filter: d => d.Id.StartsWith("CS8"),
    compilationOptions: new CSharpCompilationOptions(
        OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

// Analyzers — track any DiagnosticAnalyzer's findings.
BettererRoslynTest.Analyzers("Style", sourceFiles, analyzers);

// Syntax query — count nodes you want to eliminate (the tsquery analog).
BettererRoslynTest.SyntaxQuery("NoGoto", sourceFiles, node => node is GotoStatementSyntax);
```

`sourceFiles` is a list of `.cs` paths — a fast approximation that uses the host's references, fine
for syntax queries. For **accurate** diagnostics (correct references, your project's nullable/build
settings, the full source set, source generators), analyse the real project with
`BettererNet.Roslyn.MSBuild` instead:

```csharp
// Whole-project / whole-solution analysis via MSBuildWorkspace (needs the .NET SDK at runtime).
await new Betterer().AssertAsync(BettererProjectTest.FromProject(
    "Nullable", "src/App/App.csproj", filter: d => d.Id.StartsWith("CS8")));

await new Betterer().AssertAsync(BettererProjectTest.FromSolution("Warnings", "App.sln"));
```

Run `dotnet restore` first: the run fails when packages are missing, because the warnings that depend on
them would silently disappear. What a multi-targeted project reports for several frameworks counts once.

#### Nullable-adoption preset

Enabling nullable reference types on a mature codebase floods the build with `CS8600`–`CS86xx`
warnings. `BettererNullableTest` is a turnkey wrapper over `FromProject` that filters to exactly those
warnings (also when the project treats them as errors) with a goal of zero — set `<Nullable>enable</Nullable>` in the project, baseline the existing
warnings, then burn them down without ever letting new ones in:

```csharp
// Tracks every nullable warning in the project; goal defaults to zero (fully adopted).
await new Betterer().AssertAsync(BettererNullableTest.Create("Nullable", "src/App/App.csproj"));
```

Pass `goal:` / `deadline:` to set an intermediate target or a date by which adoption must complete. For a
whole solution, or without code, use a [build test](#build-warnings) with `"diagnostics": ["nullable"]`.

### Coverage

Track uncovered lines from a Cobertura report (e.g. `dotnet test --collect:"XPlat Code Coverage"`, or
`--collect:"Code Coverage;Format=cobertura"` with the collector of Microsoft):

```csharp
BettererCoverageTest.Create("Coverage", "coverage.cobertura.xml", goal: BettererFileTest.NoIssues);
```

### Architecture (NetArchTest)

```csharp
BettererArchTest.Create("Layering", () =>
    Types.InAssembly(assembly).That().ResideInNamespace("App.Domain")
        .ShouldNot().HaveDependencyOnAny("App.Infrastructure").GetResult());
```

### SARIF

Import any SARIF 2.1.0 report — the whole static-analysis ecosystem. Results that are suppressed, e.g.
with `#pragma warning disable`, are left out. The C# compiler writes SARIF 1.0 unless you ask for
`<ErrorLog>analysis.sarif,version=2.1</ErrorLog>`:

```csharp
BettererSarifTest.Create("Analyzers", "analysis.sarif");
// optional: levels (default {"warning","error"}), e.g. new HashSet<string> { "error" }
```

### dotnet format

Adopt strict formatting and style incrementally — the .NET answer to enabling a lint config one rule
at a time. Run `dotnet format` in *report-only* mode in CI so it lists, but doesn't apply, every
whitespace, import-ordering, and analyzer/style fix; then ingest the report:

```bash
dotnet format --verify-no-changes --report format-report.json
```

```csharp
BettererFormatTest.Create("Format", "format-report.json");
// optional: diagnostics — track only certain DiagnosticIds, e.g. new HashSet<string> { "WHITESPACE" }
```

Baseline the report, then tighten `.editorconfig` and burn the findings down without ever letting new
ones in.

### Counting

When you just have a number to drive down:

```csharp
BettererCountTest.Create("OpenTodos", CountTodos, goal: 0);
```

## Writing a custom test

The generic primitive is `BettererTest<T>`:

```csharp
new BettererTest<long>(
    name: "MyMetric",
    test: () => MeasureSomething(),        // Func<T> or Func<CancellationToken, Task<T>>
    constraint: BettererConstraints.Smaller, // compares current vs baseline
    goal: value => value == 0,             // optional
    deadline: new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero)); // optional
```

Built-in constraints: `BettererConstraints.Smaller` and `Bigger` (for `long`), and
`BettererConstraints.SetBased<T>()` (any new element is a regression). Provide your own
`BettererConstraint<T>` delegate `(current, baseline) => BettererConstraintResult` for custom logic.
Values are serialized to the results file via `IBettererSerializer<T>` (JSON by default).

For file-oriented tests, produce a `BettererFileIssues`:

```csharp
BettererFileTest.Create("MyFileTest", () =>
{
    var issues = new BettererFileIssues();
    issues.Add("src/Foo.cs", line: 10, column: 5, length: 3, message: "bad thing");
    return issues;
}, goal: BettererFileTest.NoIssues);
```

The paths start at the current directory. If yours start elsewhere, name the directory, so that the reporters
for CI systems find the files: `new BettererFileIssues { BaseDirectory = root }`.

Issues are recognized by file and message, so they are tracked even as code moves within a file. An
issue that the baseline does not have makes the test worse, **however many others were fixed**. After
renaming or moving a file its issues are therefore new; accept them with `betterernet start --update`
(or `BETTERER_UPDATE=1`).

## The results file

`.betterer.results` is a single JSON file you **commit**. Schema v2:

```json
{
  "version": 2,
  "results": {
    "InterfacesStartWithI": [ "MyApp.BadInterface" ],
    "OpenTodos": 3
  }
}
```

It is deterministic (sorted keys and values) and only rewritten when a result actually changes, so
diffs stay small. v1 files are read transparently.

## Seeding a baseline

A test that reports issues with **no baseline fails by default** — accepting a baseline is an
explicit choice. Record the current state with the `BETTERER_UPDATE` environment variable:

```bash
BETTERER_UPDATE=1 dotnet test          # xUnit
betterernet --config MyConfig.dll start  # the CLI records on first run too
```

`BETTERER_UPDATE` also accepts regressions (like betterer's `--update`). Commit the generated
`.betterer.results`; from then on, run normally.

## The CLI

Install the global tool:

```bash
dotnet tool install --global BettererNet.Cli --prerelease   # run as `betterernet`
```

### Declarative config (`betterer.json`)

The simplest setup needs **no code** — a `betterer.json` describing the data-driven test types
(regex, [build](#build-warnings), coverage, SARIF, dotnet-format). `betterernet ci` auto-detects `betterer.json` in the working
directory (or pass `--config path/to/betterer.json`); relative paths resolve against the file, and so
does the default `.betterer.results`.

```json
{
  "results": ".betterer.results",
  "tests": {
    "NoTodos":   { "type": "regex",    "pattern": "TODO", "includes": ["**/*.cs"], "ignoreCase": false },
    "Nullable":  { "type": "build",    "project": "App.sln", "diagnostics": ["nullable"], "configuration": "Release" },
    "Coverage":  { "type": "coverage", "report": "coverage.cobertura.xml", "goalZero": true },
    "Analyzers": { "type": "sarif",    "report": "analysis.sarif", "levels": ["error"] },
    "Format":    { "type": "format",   "report": "format-report.json", "diagnostics": ["WHITESPACE"] }
  }
}
```

Each test's key is its name; `goalZero: true` sets a goal of zero issues. Unknown keys and values of the
wrong type are errors. `betterernet init` scaffolds a starter `betterer.json`; its `$schema` line makes
editors complete and check the keys.

Regex tests glob from the config's directory and **exclude `**/bin/**` and `**/obj/**` by default** so
generated build output isn't counted. Override with an explicit `"excludes": [ ... ]`:

```json
"NoTodos": { "type": "regex", "pattern": "TODO", "includes": ["src/**/*.cs"], "excludes": ["**/obj/**"] }
```

### Ownership & budgets

For large teams, any test can carry two extra keys (or, in code, be wrapped with
`.WithOwnership(owner, budget)`):

```json
{
  "tests": {
    "LegacyWarnings": {
      "type": "regex", "pattern": "#pragma warning disable", "includes": ["**/*.cs"],
      "owner": "@platform-team",
      "budget": 50
    }
  }
}
```

- **`owner`** — a person or team responsible for the test's debt. It's surfaced in `betterernet results` and in
  the console reporter (`[worse] LegacyWarnings (owner: @platform-team)`) so a regression routes to whoever
  owns it, rather than the whole org.
- **`budget`** — a *hard ceiling* on the issue count, distinct from the ratchet and the goal. A run
  whose count exceeds the budget **fails the suite even if it improved on (or matched) its baseline**,
  and an over-budget result is never recorded — so a baseline can't be seeded above the ceiling. Set
  it at or above today's count to cap runaway growth while the ratchet drives the number down.

The ratchet says "no worse than last time"; the goal is the aspirational target; the budget is the
line you've decided must never be crossed.

### Compiled config (advanced)

Tests that need code — Roslyn syntax queries, NetArchTest rules, custom `BettererTest<T>` — come from
a **compiled config assembly**: a class library that implements `IBettererSuiteProvider`, passed with
`--config My.dll`. Set `<EnableDynamicLoading>true</EnableDynamicLoading>` in its project, so that the
packages it uses are copied next to `My.dll`, and rebuild it when you update the tool:

```csharp
using System.Collections.Generic;
using BettererNet;

public sealed class BettererConfig : IBettererSuiteProvider
{
    public IEnumerable<IBettererTest> GetTests()
    {
        yield return BettererRegexTest.Create("NoTodos", "TODO", new[] { "**/*.cs" });
        yield return BettererCoverageTest.Create("Coverage", "coverage.cobertura.xml");
    }
}
```

Build it, then:

| Command | Behavior |
|---|---|
| `start` (default) | Run; record improvements; **fail** on a regression. |
| `ci` | Run **without writing**; fail if the results file is out of date or regressed. |
| `watch` | Run, then re-run on `.cs` changes. |
| `precommit` | Run, then `git add` the results file on success. |
| `results` | Sum up the recorded issues by rule and folder, without running a test. |
| `init` | Scaffold a starter `betterer.json` (`--automerge` also sets up the git merge driver). |
| `merge` | Resolve a `.betterer.results` conflict (git merge-driver form). |

```bash
betterernet --config path/to/MyConfig.dll start
betterernet --config path/to/MyConfig.dll ci
```

`ci` never writes. It fails when a test got worse, and also when the results file is **out of
date**, meaning a normal run would change it: a test improved, or a new test has no recorded result
yet. Nothing is worse in that case, so the reporters name the tests concerned and the fix: run
`betterernet start` (or `precommit`) and commit the updated results file. A test that met its goal
and still matches its recorded result passes. If there is nothing to check, because no config was found or
`--filter` matches no test, every command that runs tests exits with `2`.

`results` shows where to start with the recorded issues:

```
  - Warnings (owner: @platform-team): 39 issue(s) across 5 file(s), budget: 50
      Most frequent:
        16  CS8618
        14  CS8602: Dereference of a possibly null reference.
         5  CA1822
         4  CS0162: Unreachable code detected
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

A folder counts everything below it. Both lists end after ten lines. A rule comes with its message if that is
the same for all of its issues. `--filter` selects the tests to show.

Options:

| Option | Meaning |
|---|---|
| `--config <path>` / `-c` | The `betterer.json` or compiled config that supplies the tests. |
| `--results <path>` / `-r` | Results file path (default `.betterer.results`, beside `betterer.json` if there is one). |
| `--filter <regex>` / `-f` | Run only matching test names; repeatable; a leading `!` negates. |
| `--update` / `-u` | Accept regressions and record them. |
| `--strict` | Never accept regressions, even with `--update`. |
| `--workers <n>` / `-w` | Run up to *n* tests concurrently. |
| `--reporter <name>` / `-R` | `console` (default), `github`, `azure`, or `silent` (case-insensitive). |
| `--sarif <path>` | Also write a SARIF 2.1.0 report of the current issues (composes with the reporter). |
| `--markdown <path>` | Also write a markdown run summary (verdict, per-test table, new issues) — post it as a PR comment from CI. |
| `--history <path>` | Append a per-test count snapshot to a history file and render a markdown trend (burn-down) beside it. |
| `--silent` / `-s` | Suppress reporter output. |

Exit codes: `0` success, `1` a test failed or (`ci` only) the results file is out of date, `2` nothing
could be checked: bad arguments, an unreadable config or results file, or no test to run.

## Merge & automerge

`.betterer.results` changes on many branches, so merges can conflict. `betterernet merge` applies what
**both** branches fixed and added since their common base, so no branch's improvements are lost. Of two
numbers it keeps the one further from the base, or the base itself if they moved in opposite directions.
Without a base (`merge <ours> <theirs>`) lists take their intersection and numbers the minimum.

If a file has several equal issues, the closest line decides which of them a branch fixed. After large edits
that can be wrong. `ci` then fails on the merged branch, and `betterernet start --update` corrects the file.

`betterernet init --automerge` writes a `.gitattributes` entry and configures the git merge driver so
conflicts resolve automatically:

```
.betterer.results merge=betterer
```

## Reporters & CI

- **console** (default): a per-test line plus a summary; on a regression it lists the specific new
  issues (`file:line message`).
- **github**: per-new-issue `::error file=,line=` annotations (so they land on the PR diff), a
  test-level error for other failures, and a markdown summary appended to `$GITHUB_STEP_SUMMARY` — use
  `--reporter github` in GitHub Actions.
- **azure**: the same for Azure Pipelines. Every new issue is an error with its file and line
  (`##vso[task.logissue]`), and the summary appears in the tab *Extensions* of the run.
- **silent**: no output.

In `ci`, `--markdown` and all reporters except `silent` report an out-of-date results file as a failure and
say how to fix it.

Additionally, `--sarif <path>` writes a SARIF 2.1.0 report of the current issues alongside the chosen
reporter — upload it to GitHub Code Scanning, or re-import it with `BettererSarifTest`. The paths in it
start at the root of the repository. If a test could not run, the report says so with
`executionSuccessful: false`, and the `--history` trend shows a gap.

A minimal GitHub Actions step:

```yaml
- run: betterernet --config path/to/MyConfig.dll ci --reporter github
```

And for Azure Pipelines:

```yaml
- script: betterernet --config path/to/MyConfig.dll ci --reporter azure
  displayName: Betterer
```

(For the xUnit workflow, just run `dotnet test`; failures appear as normal test failures.)

## FAQ

**Do I commit `.betterer.results`?** Yes — it is the shared baseline.

**A test fails on a fresh checkout with no baseline.** That's by design. Run once with
`BETTERER_UPDATE=1` (or `allowFirstFailure: true`) to record the baseline, then commit it.

**`betterernet ci` fails although nothing got worse.** Then the results file is out of date: a
test improved (or is new) and the updated `.betterer.results` was not committed. Run
`betterernet start`, or your tests, and commit the file; `betterernet precommit` in a git hook does this for you.

**xUnit vs CLI — which do I use?** Either, or both: they share the same engine and results file.
xUnit fits teams already running `dotnet test`; the CLI fits dedicated `ci`/`watch`/`merge` flows.

**How do I temporarily run one test?** `--filter <regex>` on the CLI, or your normal xUnit filters.

See [ROADMAP.md](ROADMAP.md) for what's implemented and what's planned.
