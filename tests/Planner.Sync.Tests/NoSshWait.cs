using System.Runtime.CompilerServices;

namespace Planner.Sync.Tests;

/// <summary>
/// Every remote in these tests is a local folder, so git never needs ssh. Should an address still be read as ssh (git takes
/// "C:\..." for the host "C"), ssh must not start: it can wait on a prompt for as long as the run lasts. libgit2 runs
/// GIT_SSH_COMMAND as a program name, so a name that does not exist makes such a call fail at once.
/// </summary>
internal static class NoSshWait
{
    [ModuleInitializer]
    internal static void Set() => Environment.SetEnvironmentVariable("GIT_SSH_COMMAND", "asterly-tests-start-no-ssh");
}
