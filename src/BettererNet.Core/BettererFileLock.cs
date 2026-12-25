using System.Security.Cryptography;
using System.Text;

namespace BettererNet;

/// <summary>
/// Lets one thread at a time use a results file, in all processes of the user: `dotnet test` runs the target
/// frameworks of a project in parallel, and test projects can share a file.
/// </summary>
internal static class BettererFileLock
{
    /// <summary>Run <paramref name="action"/> while nobody else uses the file.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="action">What to do. It must not wait for other work, because a mutex belongs to its thread.</param>
    public static T Run<T>(string path, Func<T> action)
    {
        var name = $"BettererNet-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..32]}";
        using var mutex = new Mutex(name, new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        try
        {
            mutex.WaitOne();
        }
        catch (AbandonedMutexException)
        {
            // Another process was stopped in between. The file is never half written, so this one can go on.
        }

        try
        {
            return action();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}
