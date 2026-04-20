using System.Reflection;

namespace DOL.GS.Versioning;

public static class ApplicationVersion
{
    private static readonly Assembly Assembly = typeof(ApplicationVersion).Assembly;

    public static string ServiceName =>
        Assembly.GetName().Name ?? "GameServer";

    public static string Value =>
        Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetName().Version?.ToString()
        ?? "unknown";
}
