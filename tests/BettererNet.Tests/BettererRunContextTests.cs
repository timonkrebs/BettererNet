using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRunContextTests : TestInDirectory
{
    private BettererRunContext Context => new(Root);

    [Fact]
    public void GetFullPath_StartsInTheBaseDirectory()
    {
        var outside = Path.Combine(Path.GetDirectoryName(Root)!, "A.cs");

        Assert.Equal(Path.Combine(Root, "src", "A.cs"), Context.GetFullPath("src/A.cs"));
        Assert.Equal(outside, Context.GetFullPath("../A.cs"));
        Assert.Equal(outside, Context.GetFullPath(outside));
    }

    [Theory]
    [InlineData(new[] { "**/*.cs" }, null, null, new[] { "B.cs", "a.cs", "robin/a.cs", "src/a.cs", "src2/a.cs" })]
    [InlineData(new[] { "**/*.cs" }, new[] { "src*/**", "obj/**" }, null, new[] { "B.cs", "a.cs", "bin/x.cs", "robin/a.cs" })] // instead of the defaults
    [InlineData(new[] { "*.cs", "**/a.*" }, new string[0], null, new[] { "B.cs", "a.cs", "robin/a.cs", "src/a.cs", "src/a.txt", "src2/a.cs" })]
    [InlineData(new[] { "**/*.cs" }, null, "src/bin", new[] { "src/bin/x.cs" })] // the defaults apply to what is in the directory
    public void FindFiles_ReturnsFullPaths_InTheSameOrderOnEveryMachine(string[] includes, string[]? excludes, string? directory, string[] expected)
    {
        foreach (var file in new[] { "src2/a.cs", "src/a.txt", "src/a.cs", "src/bin/x.cs", "robin/a.cs", "obj/x.cs", "bin/x.cs", "a.cs", "B.cs" })
        {
            Write(file);
        }

        Assert.Equal(expected.Select(PathOf), Context.FindFiles(includes, excludes, directory));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("moved")]
    public void FindFiles_WithoutAMatch_Fails_InsteadOfLookingClean(string directory)
    {
        Write("a.txt");

        var error = Assert.Throws<InvalidDataException>(() => Context.FindFiles(["**/*.cs", "*.vb"], directory: directory));

        Assert.Equal($"No file in '{PathOf(directory)}' matches **/*.cs, *.vb.", error.Message);
    }

    // All issues of a folder that somebody moved would seem to be fixed. A kind of file can be missing.
    [Fact]
    public void FindFiles_NeedsAMatchForEachGlobThatNamesAFolderOrAFile()
    {
        Write("src/a.cs");

        Assert.Equal([PathOf("src/a.cs")], Context.FindFiles(["src/**/*.cs", "**/*.vb", "*.vb"]));
        foreach (var glob in new[] { "test/**/*.cs", "Program.cs", "src/obj/*.cs" })
        {
            var error = Assert.Throws<InvalidDataException>(() => Context.FindFiles(["src/**/*.cs", glob]));
            Assert.Equal($"No file in '{Root}' matches {glob}.", error.Message);
        }
    }

    [Theory]
    [InlineData("../*.cs")]
    [InlineData("src\\..\\..\\*.cs")]
    public void FindFiles_DoesNotLeaveTheDirectory(string glob)
    {
        foreach (var find in new Func<object>[] { () => Context.FindFiles(["*.cs", glob]), () => Context.FindFiles(["*.cs"], [glob]) })
        {
            Assert.Equal($"'{glob}' leaves the directory. Name the directory to search instead.", Assert.Throws<ArgumentException>(find).Message);
        }
    }

    // The results file contains what was found, so every run would find more.
    [Fact]
    public void FindFiles_LeavesOutTheResultsFile_AndWhatGitKeeps()
    {
        foreach (var file in new[] { "a.txt", ".gitignore", ".betterer.results", "src/.betterer.results", ".git/config", "src/.git/hooks/pre-commit.sample" })
        {
            Write(file);
        }

        Assert.Equal([PathOf(".gitignore"), PathOf("a.txt")], Context.FindFiles(["**/*"], excludes: []));
    }

    [Theory]
    [InlineData("App/Order.cs", "App/Order.cs")]
    [InlineData("./App/../Order.cs", "Order.cs")]
    [InlineData("../Lib/Price.cs", "../Lib/Price.cs")]
    public void MakePortable_StartsInTheBaseDirectory(string file, string expected)
    {
        Assert.Equal(expected, Context.MakePortable(file));
        Assert.Equal(expected, Context.MakePortable(file.Replace('/', '\\')));
        Assert.Equal(expected, Context.MakePortable(PathOf(file)));
        Assert.False(Path.IsPathRooted(Context.MakePortable(PathOf(file).ToUpperInvariant()))); // on Windows and macOS, that is the same file
    }

    [Theory]
    [InlineData("/another-machine/App/Order.cs")]
    [InlineData("C:/another-machine/App/Order.cs")]
    [InlineData("//server/another-machine/App/Order.cs")]
    public void MakePortable_KeepsAPathFromAnotherMachine(string file)
    {
        Assert.Equal(file, Context.MakePortable(file));
        Assert.Equal(file, Context.MakePortable(file.Replace('/', '\\')));
    }

    [Fact]
    public void MakePortable_KeepsAnAddress() =>
        Assert.Equal("https://example.com/a/../login", Context.MakePortable("https://example.com/a/../login"));

    [Fact]
    public void MakePortable_StartsInTheBaseDirectory_AlsoIfThatIsTheRootOfADrive()
    {
        var drive = Path.GetPathRoot(Root)!;

        Assert.Equal(Path.GetRelativePath(drive, Root).Replace('\\', '/') + "/A.cs", new BettererRunContext(drive).MakePortable(PathOf("A.cs")));
    }
}
