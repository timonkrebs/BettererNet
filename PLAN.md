# Rework plan

This is the working plan for the findings of the architecture review of `6eb2cd9` (0.4.0-alpha). It is ticked
off step by step and removed at the end: what is done goes into the changelog, what stays open into the roadmap.

## Rules while working on it

- Work on `claude/charming-bell-iq2emr`. One commit or more per step, each of them green. Push after every step.
- Done means: `dotnet build BettererNet.slnx -c Release` without a warning in `src`, all test projects green, the
  self-check (`dotnet run --project src/BettererNet.Cli -c Release --no-build -- ci`) green, docs and changelog
  up to date, and an independent review of the diff without an open finding. After each push, run the CI workflow
  on the branch, because only that covers Windows.
- Every wrong result gets a test that fails without the fix. Behaviour tests must survive steps 6 to 8.
- No release, no merge, no version bump. The packages stay on an explicit list in `release.yml`.
- Leave alone: matching equal issues by the closest line, the three-way merge and its git driver, the inner
  workings of `DotnetBuild`, the CRLF handling of the regex test, "nothing checked is not clean" with exit code 2.

## Findings and steps

Wrong results today

- [x] **1. Test adapters bypass the engine.** On CI they accept an improvement that nobody committed, so it can be
  lost again. Equal names overwrite each other. A failure does not say what is new. *Step 4*
- [x] **2. Paths are normalized in seven places, and not at all for coverage.** Unchanged lines count as new when a
  second project is covered; a single covered file records the path of the machine. *Steps 3 and 7*
- [x] **3. `--cache` can hide a regression.** *Step 1*
- [x] **4. A typo in a value of `betterer.json` empties the baseline** (`"levels": ["eror"]`). *Step 2*

Structural causes

- [x] **5. The engine finds the new issues and forgets them.** Reporters compare again, seven files guess the kind
  of a result from its JSON, architecture rules do not name the type, 99.5 passes a budget of 10. *Step 6*
- [x] **6. Options of a test have no home.** `goal` and `deadline` in 17 signatures, no `deadline` or `skip` in
  `betterer.json`, a wrapper for owner and budget that copies every property. *Step 7*
- [x] **7. The results format** stores a derived `hash`, lacks the rule, and overwrites files of a newer version.
  The SARIF export knows neither rule nor level. *Step 8*

Accidental complexity

- [x] **8. Three ways to count compiler warnings.** *Step 5*
- [x] **9. 13 packages where 5 would do.** *Step 11*
- [x] **10. The command line** parses twice, has no `--help`, accepts options that a command ignores, crashes on a
  report path it cannot write, and reports only after the last test. *Step 9*
- [x] **11. Compiled configs** need a loader, an interface and build settings, and nothing tests them. *Step 10*
- [x] **12. `--history`** stores what git already knows and conflicts between branches. *Step 5*
- [x] **13. Dead weight:** `tools/InspectCodeSnapshot`, the reader for format 1, the roadmap, the README layout. *Step 5*

Found on the way, fixed with the step they belong to

- [x] A bug in a goal or constraint of one test aborts the whole run. *Step 2*
- [x] A count of 0 without a goal fails its first run in a test framework. *Step 4*
- [x] The markdown summary gives no reason for failed, expired or over-budget tests. *Step 6*
- [x] After its deadline, a test rewrites the results file although nothing changed. *Step 6*
- [x] Every array is sorted, so a result whose order matters is worse on an identical run. *Step 6*
- [x] `init --automerge` registers `.betterer.results` even if `betterer.json` names another file. *Step 9*

## Target design

Some of it became simpler on the way: the command line is part of `BettererNet.Core` and parses its few options itself, the
old names on NuGet get no packages without code, `BiggerIsBetter` and `Tolerance` are options of the test, a list of issues
needs no key in the results file, and git shows the history.


### Concepts

A **test** measures something and returns a **result**. A result is either a **number** or a list of **issues**.
An issue has a message, and optionally a file with line and column, a rule and a level. There is one engine for the
command line and for test frameworks. It measures, judges, and then records.

### Core API

```csharp
public sealed record BettererTest
{
    // () => 12, () => names, () => new BettererIssues { ... }, or async with the context
    public BettererTest(string name, Func<double> measure);
    public BettererTest(string name, Func<IEnumerable<string>> measure);
    public BettererTest(string name, Func<BettererResult> measure);
    public BettererTest(string name, Func<BettererRunContext, CancellationToken, Task<BettererResult>> measure);

    public string Name { get; }
    public double? Goal { get; init; }              // complete once the result is this good
    public DateTimeOffset? Deadline { get; init; }  // from then on it fails until it meets the goal
    public bool IsSkipped { get; init; }
    public string? Owner { get; init; }
    public double? Budget { get; init; }            // no run may exceed it
}

public abstract class BettererResult { public abstract double Count { get; } /* compare, merge, read, write */ }
public sealed class BettererNumber(double value, bool biggerIsBetter = false) : BettererResult;
public sealed class BettererIssues : BettererResult, IReadOnlyCollection<BettererIssue>;
public sealed record BettererIssue(string Message) { File, Line, Column, Rule, Level }
public enum BettererLevel { None, Note, Warning, Error }
```

Options are set with `with` or an initializer, the same way for every test type:

```csharp
BettererRegexTest.Create("No TODOs", "TODO", ["**/*.cs"]) with { Goal = 0, Owner = "@platform", Budget = 50 }
```

This drops `BettererTest<T>`, `IBettererTest`, constraints, serializers, `BettererCount`, `JsonCanonicalizer`,
`WithOwnership`, `BettererCountTest`, `BettererFileTest` and the old `BettererResult`.

### Running

```csharp
BettererRunner.RunAsync(tests, resultsPath, new BettererRunOptions { Update, IsReadOnly, AcceptNew, Workers, BaseDirectory, Finished }, ct)
```

- Measure without a lock, judge against the baseline, record under one lock per file after reading it again.
- `BettererRunSummary` refers to its `Test` (nothing is copied) and has `Status`, `Result`, `Baseline`, `NewIssues`,
  `Error` and one `Reason`, the sentence every front end shows. It is a failure exactly if there is a reason.
- Recorded is what is new, better or accepted. `Same` never touches the file.
- An exception in any part of a test fails this test, not the run.

### Paths

One rule: paths are relative to the **base directory**, which is the directory of `betterer.json`, of the test
project, or else the current one. The context resolves the inputs of a test against it, the runner makes the paths
of the issues relative to it. No factory has a `baseDirectory`; the regex test has a `directory` to search.

### Test frameworks

`new Betterer().AssertAsync(test, allowFirstFailure)` in Core, for every framework. On CI (`CI`, `TF_BUILD`,
`TEAMCITY_VERSION`, `JENKINS_URL`) it is read-only like `betterernet ci`, unless `BETTERER_UPDATE` is set.

### Results file, version 3

```json
{
  "version": 3,
  "results": {
    "Coverage": { "number": 71.5, "biggerIsBetter": true },
    "Layering": { "issues": ["App.Order", "App.Price"] },
    "No async void": {},
    "No warnings": {
      "files": {
        "src/A.cs": [
          { "line": 14, "column": 20, "rule": "CS8603", "message": "Possible null reference return." }
        ]
      }
    }
  }
}
```

- One line per issue, sorted by line number. No hash, no length. A newer version is an error.
- Version 2 is read (the rule is split off its message there, and only there) and replaced at the next recording.
- An issue is recognized by file and `rule: message`, so an old baseline fits the new results.

### Command line

`BettererNet.CommandLine` is a library with one public type, `BettererCli.RunAsync(args, tests)`. The tool
`BettererNet.Cli` only calls it. Parsing with `System.CommandLine`: options per command, `--help`, `--version`,
Ctrl+C. Commands: `init`, `start`, `ci`, `watch`, `precommit`, `results`, `history`, `merge`. A script replaces
compiled configs:

```csharp
#:package BettererNet.CommandLine@0.5.0-alpha
return await BettererCli.RunAsync(args, [new BettererTest("Open TODOs", () => 12)]);
```

### Packages

Core (engine, `Betterer`, regex, build, SARIF, format, coverage), CommandLine, Cli, NetArchTest, Roslyn. The names
Xunit, NUnit, MSTest, TUnit, Regex, Coverage, Format and Sarif stay on NuGet as packages without code that depend on
Core, all packed from one project. `BettererNet.Roslyn.MSBuild` gets no new version.

## Steps

- [x] **1. Remove the run cache** (3): `BettererCache`, `BettererFileFingerprint`, fingerprints in all factories,
  `--cache`, `--cache-path`, docs, tests.
- [x] **2. Reject wrong values** (4): unknown SARIF levels fail with the allowed ones; exceptions in goal,
  constraint or serializer fail only their test.
- [x] **3. Portable coverage paths** (2): resolve through `<source>`, store relative to a base directory.
- [x] **4. One engine for test frameworks** (1): `Betterer` in Core on top of `BettererRunner`, read-only on CI,
  measured outside the lock, lists the new issues, detects equal names; the adapter packages forward to it.
- [x] **5. Delete** (8, 12, 13): `BettererNet.Roslyn.MSBuild`, `BettererRoslynTest.Diagnostics`, `--history` (a
  command `history` reads git instead), `tools/`, format 1, the old roadmap; `.slnx` instead of `.sln`.
- [x] **6. Typed results** (5): number and issues, comparison with the new issues, one reason, two-phase runner.
- [x] **7. Options on the test and one base directory** (6, 2): `goal`, `deadline`, `skip` in `betterer.json` too.
- [x] **8. Results format 3** (7), SARIF export with rule and level, `results` without parsing messages.
- [x] **9. Command line** (10): library, `System.CommandLine`, internal types, live output, clean errors.
- [x] **10. Scripts instead of compiled configs** (11), tested in CI with the packed packages.
- [x] **11. Packages** (9).
- [ ] **12. Finish:** README, documentation, changelog with an upgrade guide, review of the whole diff, pull request.
