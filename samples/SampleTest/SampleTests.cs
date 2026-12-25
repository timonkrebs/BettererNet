using System.Reflection;
using BettererNet;
using NetArchTest.Rules;
using Xunit;

namespace SampleTest;

/// <summary>
/// SampleProject breaks all of these rules. The known issues are in .betterer.results. A new one fails its test, and a
/// fixed one is removed from the file.
/// </summary>
public class SampleTests
{
    private static readonly Assembly Sample = typeof(SampleProject.Program).Assembly;

    [Fact]
    public Task InterfacesStartWithI() => new Betterer().AssertAsync(BettererArchTest.Create(
        "Interfaces start with I",
        () => Types.InAssembly(Sample).That().AreInterfaces().Should().HaveNameStartingWith("I").GetResult()));

    // Any code can find issues. It only has to return their names.
    [Fact]
    public Task AsyncMethodsEndWithAsync() => new Betterer().AssertAsync(new BettererTest(
        "Async methods end with Async",
        () =>
            from type in Sample.GetTypes()
            from method in type.GetRuntimeMethods()
            where method.ReturnType.IsAssignableTo(typeof(Task)) && !method.Name.EndsWith("Async")
            select $"{type.FullName}.{method.Name}"));

    // Paths start in the directory of this project.
    [Fact]
    public Task NoConsoleWriteLine() => new Betterer().AssertAsync(BettererRegexTest.Create(
        "No Console.WriteLine", @"Console\.WriteLine", ["**/*.cs"], directory: "../SampleProject"));

    // A number may go down, but not up.
    [Fact]
    public Task PublicTypes() => new Betterer().AssertAsync(new BettererTest(
        "Public types", () => Sample.GetExportedTypes().Length));
}
