namespace BettererNet;

/// <summary>
/// The command line of BettererNet, for scripts that define tests in C#. The tool <c>betterernet</c> is the same without
/// tests of its own.
/// </summary>
public static class BettererCli
{
    /// <summary>
    /// Run a command, such as <c>start</c> or <c>ci</c>, on the given tests and on those of a <c>betterer.json</c> next to the
    /// script, if there is one. <c>--help</c> lists the commands.
    /// </summary>
    /// <param name="args">The arguments of the program.</param>
    /// <param name="tests">The tests that the script defines.</param>
    /// <returns>
    /// The exit code: 0 if everything is fine, 1 if a test failed, and 2 if the command could not do its work, for example
    /// because of an unknown option.
    /// </returns>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, params IEnumerable<BettererTest> tests)
    {
        var script = AppContext.GetData("EntryPointFilePath") as string; // set by the .NET SDK
        var isLocalTool = Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet";
        var tool = isLocalTool ? "dotnet betterernet" : "betterernet";
        var commands = new BettererCommands(tests, Console.Out, Console.Error, Directory.GetCurrentDirectory(), script, tool);

        // A script that forgets to return the code would end with 0, which passes for a success.
        return Environment.ExitCode = await commands.RunAsync(args).ConfigureAwait(false);
    }
}
