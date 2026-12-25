using Xunit;

namespace BettererNet.Tests;

public sealed class BettererRepositoryPathTests : TestInDirectory
{
    [Theory]
    [InlineData("src/A.cs", "tool/src/A.cs")]
    [InlineData("../B.cs", "B.cs")]
    [InlineData("missing.cs", "missing.cs")]
    [InlineData("/from/another/machine.cs", "/from/another/machine.cs")]
    public void Paths_StartAtTheRootOfTheRepository(string file, string expected)
    {
        Directory.CreateDirectory(PathOf(".git"));
        Write("tool/src/A.cs");
        Write("B.cs");

        Assert.Equal(expected, BettererRepositoryPath.Of(file, PathOf("tool")));
    }

    [Fact]
    public void Submodule_IsARepositoryOfItsOwn()
    {
        Directory.CreateDirectory(PathOf(".git"));
        Write("module/.git", "gitdir: ../.git/modules/module"); // here it is a file, as in a worktree
        Write("module/src/A.cs");

        Assert.Equal("src/A.cs", BettererRepositoryPath.Of("A.cs", PathOf("module/src")));
    }

    [Fact]
    public void WithoutARepository_PathsStayAsTheyAre()
    {
        // The temporary directory could be in a repository, but not the root of the file system.
        var root = Path.GetPathRoot(Root)!;
        var file = Path.GetRelativePath(root, Write("A.cs"));

        Assert.Null(BettererRepositoryPath.FindRoot(root));
        Assert.Equal(file, BettererRepositoryPath.Of(file, root));
    }
}
