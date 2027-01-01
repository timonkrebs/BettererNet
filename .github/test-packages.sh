#!/usr/bin/env bash
# Uses the packages as people do: the tool, git with the merge driver that the tool sets up, and tests in a C# script.
# Build the solution in Release before.
set -euxo pipefail # -x shows which check failed

fails() { local code=0; "$@" || code=$?; [ $code = 1 ]; }

cd "$(dirname "$0")/.."
work=$(cd "$(mktemp -d "${RUNNER_TEMP:-/tmp}/betterernet.XXXXXX")" && pwd)
# Nothing comes from an earlier run, and nothing stays behind.
export NUGET_PACKAGES="$work/cache" DOTNET_CLI_HOME="$work" DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false PATH="$work/tools:$PATH"
dotnet pack BettererNet.slnx --configuration Release --no-build -p:Version=0.0.0-ci --output "$work/packages"

# The release publishes the packages on its list, and there should not be any others.
diff <(cd "$work/packages" && ls *.nupkg | sed 's/\.0\.0\.0-ci\.nupkg$//' | sort) \
  <(sed -n '/packages=(/,/)/p' .github/workflows/release.yml | grep -o 'BettererNet\.[A-Za-z]*' | sort)

# Two branches fix issues whose entries in the results file are neighbours, which git cannot merge on its own.
export GIT_AUTHOR_NAME=ci GIT_AUTHOR_EMAIL=ci@example.invalid GIT_COMMITTER_NAME=ci GIT_COMMITTER_EMAIL=ci@example.invalid
test_merge() {
  for file in A.cs B.cs C.cs; do echo "// TODO" > $file; done
  "$@" init
  "$@" init --automerge
  "$@" start
  "$@" ci
  git add . && git commit -m "Record the first results"

  git switch -c other && fix A.cs "$@"
  git switch main && fix B.cs "$@"
  git merge --no-edit other
  "$@" ci
  git ls-files --eol .betterer.results | grep '^i/lf '
}
fix() { echo "// done" > $1; "${@:2}" start; git commit -am "Fix $1"; }

dotnet tool install BettererNet.Cli --version 0.0.0-ci --source "$work/packages" --tool-path "$work/tools"
git init --initial-branch main "$work/project"
cd "$work/project"
test_merge betterernet

echo "// TODO" > D.cs
fails betterernet ci

# Git merges at the top of the repository, where dotnet does not find the tool of this folder.
# A shell, and git, could misunderstand its name.
git init --initial-branch main "$work/repository"
cd "$work/repository"
mkdir "./-it's \$5 (50%Off)" && cd "./-it's \$5 (50%Off)"
dotnet new tool-manifest
dotnet tool install BettererNet.Cli --version 0.0.0-ci --add-source "$work/packages"
test_merge dotnet betterernet

# A script tests a project, and notices when that project changes.
mkdir "$work/script" "$work/script/app" "$work/script/tests" && cd "$work/script"
echo '<configuration><packageSources><add key="ci" value="../packages" /></packageSources></configuration>' > nuget.config
echo '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>' > app/App.csproj
echo 'public interface IOrder;' > app/Order.cs
cat > tests/betterer.cs <<'EOF'
#:package BettererNet.NetArchTest@0.0.0-ci
#:package BettererNet.Roslyn@0.0.0-ci
#:project ../app/App.csproj
#:property PublishAot=false
using BettererNet;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NetArchTest.Rules;

return await BettererCli.RunAsync(
    args,
    BettererArchTest.Create("Interfaces start with I", () => Types.InAssembly(typeof(IOrder).Assembly)
        .That().AreInterfaces().Should().HaveNameStartingWith("I").GetResult()),
    BettererRoslynTest.Create("No goto", ["**/*.cs"], node => node is GotoStatementSyntax, directory: "../app"));
EOF
dotnet tests/betterer.cs
dotnet tests/betterer.cs -- ci

echo 'public interface Customer;' > app/Customer.cs
fails dotnet tests/betterer.cs -- ci

# Without a file for .NET 9, NuGet refuses the package there. Otherwise, only the compiler would complain.
sed 's/net10.0/net9.0/' app/App.csproj > app/Old.csproj
(dotnet add app/Old.csproj package BettererNet.Core --version 0.0.0-ci || true) | grep NU1202
