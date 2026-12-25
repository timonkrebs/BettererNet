# BettererNet

[![CI](https://github.com/timonkrebs/BettererNet/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/timonkrebs/BettererNet/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/vpre/BettererNet.Cli.svg?label=BettererNet.Cli)](https://www.nuget.org/packages/BettererNet.Cli)

Improve a .NET code base step by step. BettererNet records the issues that are there today and fails as soon as
somebody adds a new one. When an issue is fixed, that is recorded too, so it cannot come back.

An issue is a warning of the compiler or an analyzer, a match of a pattern, a line without test coverage, a type that
breaks a rule of your architecture, or anything else that you can list or count. The idea comes from
[betterer](https://github.com/phenomnomnominal/betterer) for JavaScript.

> **Status: alpha.** The API and the format of the results can still change between versions. The
> [changelog](https://github.com/timonkrebs/BettererNet/blob/main/CHANGELOG.md) says what to do then.

## Quick start

You need the [.NET SDK 10](https://dotnet.microsoft.com/download) or a newer one.

```bash
dotnet tool install --global BettererNet.Cli --prerelease
betterernet init
```

This creates a `betterer.json`. List there what you want to get rid of:

```json
{
  "tests": {
    "Nullable warnings": { "type": "build", "project": "App.slnx", "diagnostics": ["nullable"] },
    "No Console.WriteLine": { "type": "regex", "pattern": "Console\\.WriteLine", "includes": ["src/**/*.cs"] }
  }
}
```

`betterernet start` records the issues of today in `.betterer.results`. Commit both files. From then on, the same command
fails if there is a new issue, and records the ones that are gone:

```
  [worse] Nullable warnings: 214 -> 215
      got worse: 1 new issue(s)
      + src/Orders/Order.cs:14:20 CS8603: Possible null reference return.
  [better] No Console.WriteLine: 12 -> 9
FAILED: 2 test(s), 1 better, 1 worse.
```

On a CI system, run `betterernet ci`. It records nothing, and also fails if somebody forgot to commit progress.

## In a test project

The same works with xUnit, NUnit, MSTest, TUnit and every other test framework, in a project for .NET 10 or newer:

```bash
dotnet add package BettererNet.Core --prerelease
dotnet add package BettererNet.NetArchTest --prerelease # only for this example
```

```csharp
using BettererNet;
using NetArchTest.Rules;
using Xunit;

public class ArchitectureTests
{
    [Fact]
    public Task DomainDoesNotKnowTheDatabase() => new Betterer().AssertAsync(
        BettererArchTest.Create("Domain does not know the database", () => Types.InAssembly(typeof(Order).Assembly)
            .That().ResideInNamespace("App.Domain")
            .ShouldNot().HaveDependencyOnAny("App.Database")
            .GetResult()));
}
```

Somebody has to agree to the first issues, so run the tests once with the environment variable `BETTERER_UPDATE=1` and
commit the `.betterer.results` in the directory of the test project.

## What you can track

| Issues | In `betterer.json` | In C# |
|---|---|---|
| Warnings of the compiler and of analyzers | `build` | `BettererBuildTest` |
| Matches of a regular expression | `regex` | `BettererRegexTest` |
| Lines without test coverage | `coverage` | `BettererCoverageTest` |
| Changes that `dotnet format` would make | `format` | `BettererFormatTest` |
| Reports of other tools, in the SARIF format | `sarif` | `BettererSarifTest` |
| Types that break a rule of your architecture | | `BettererArchTest`, package `BettererNet.NetArchTest` |
| Pieces of syntax, such as `goto` | | `BettererRoslynTest`, package `BettererNet.Roslyn` |
| Any other list or number | | `BettererTest` |

Tests in C# run in a test project, or without one in a
[script](https://github.com/timonkrebs/BettererNet/blob/main/DOCUMENTATION.md#scripts). Each test can have a goal with a
deadline, a budget and an owner.

The [documentation](https://github.com/timonkrebs/BettererNet/blob/main/DOCUMENTATION.md) describes all of this, and
also the merging of the results of two branches and the reports for GitHub Actions, Azure Pipelines and GitHub Code
Scanning. The [roadmap](https://github.com/timonkrebs/BettererNet/blob/main/ROADMAP.md) lists ideas for later.

## Contributing

```bash
dotnet build BettererNet.slnx --configuration Release
dotnet test BettererNet.slnx --configuration Release --no-build
dotnet run --project src/BettererNet.Cli --configuration Release --no-build # BettererNet checks itself
```

The last command records progress. It builds everything in Debug, including the tool, so the tool itself has to run in
Release. The packages in `src` build with warnings as errors and need XML comments on their public API. On macOS, run the
tests with `TMPDIR=/private/tmp`, because the usual directory for temporary files is behind a link there.
