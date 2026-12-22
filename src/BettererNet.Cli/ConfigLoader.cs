using System.Reflection;
using System.Runtime.Loader;

namespace BettererNet.Cli;

/// <summary>Loads the tests from a compiled config assembly (the .NET analog of betterer's `.betterer.ts`).</summary>
public static class ConfigLoader
{
    /// <summary>
    /// Load the assembly at <paramref name="configAssemblyPath"/> and return the tests of the first
    /// <see cref="IBettererSuiteProvider"/> implementation it contains.
    /// </summary>
    /// <exception cref="FileNotFoundException">The assembly does not exist.</exception>
    /// <exception cref="InvalidOperationException">The assembly contains no suite provider.</exception>
    public static IEnumerable<IBettererTest> Load(string configAssemblyPath)
    {
        var fullPath = Path.GetFullPath(configAssemblyPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"Config assembly not found: {fullPath}");
        }

        var context = new ConfigLoadContext(fullPath);
        var assembly = context.LoadFromAssemblyPath(fullPath);

        var providerType = assembly.GetTypes().FirstOrDefault(type =>
            typeof(IBettererSuiteProvider).IsAssignableFrom(type) && type is { IsAbstract: false, IsInterface: false });

        if (providerType is null)
        {
            throw new InvalidOperationException(
                $"No public IBettererSuiteProvider implementation found in '{configAssemblyPath}'.");
        }

        var provider = (IBettererSuiteProvider)Activator.CreateInstance(providerType)!;
        return provider.GetTests().ToList();
    }

    // Resolves the config's own dependencies from its directory, while sharing the BettererNet
    // assemblies the host ships so IBettererTest unifies across the two load contexts. The others
    // (BettererNet.Roslyn, BettererNet.NetArchTest, ...) come with the config.
    private sealed class ConfigLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;

        public ConfigLoadContext(string configPath)
            : base(isCollectible: false) => _resolver = new AssemblyDependencyResolver(configPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name?.StartsWith("BettererNet", StringComparison.Ordinal) == true
                && File.Exists(Path.Combine(AppContext.BaseDirectory, $"{assemblyName.Name}.dll")))
            {
                return null; // defer to the host
            }

            var path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }
    }
}
