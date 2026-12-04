namespace WorldOverhaul.Injector;

// The running launcher version is the installed launcher version: the updater
// replaces worldOverhaul.exe and restarts it, so a running process always
// describes the payload currently on disk.
internal static class InjectorBuild
{
    internal static System.Version Installed { get; } =
        typeof(InjectorBuild).Assembly.GetName().Version ?? new System.Version(0,0,0,0);
    internal static string Display { get; } = Installed.ToString(3);
    internal static string LockId { get; } = Installed.ToString();
}
