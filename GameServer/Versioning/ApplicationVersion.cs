using System;
using System.Reflection;
using System.Text.RegularExpressions;

namespace DOL.GS.Versioning;

public static class ApplicationVersion
{
    private static readonly Assembly Assembly = typeof(ApplicationVersion).Assembly;
    private static readonly Regex SemanticVersion = new(
        @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-(?:0|[1-9]\d*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*))*)?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string ServiceName =>
        Assembly.GetName().Name ?? "GameServer";

    public static string Value =>
        Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetName().Version?.ToString()
        ?? "unknown";

    public static bool TryParseReleaseIdentity(string value, out string version, out string commitSha)
    {
        version = null;
        commitSha = null;
        int separator = value.IndexOf('+');
        if (separator <= 0 || separator != value.LastIndexOf('+'))
            return false;

        string candidateVersion = value[..separator];
        string candidateSha = value[(separator + 1)..];
        if (!SemanticVersion.IsMatch(candidateVersion) || candidateSha.Length != 40)
            return false;

        for (int index = 0; index < candidateSha.Length; index++)
        {
            if (!Uri.IsHexDigit(candidateSha[index]))
                return false;
        }

        version = candidateVersion;
        commitSha = candidateSha.ToLowerInvariant();
        return true;
    }

    public static bool TryGetReleaseIdentity(out string version, out string commitSha) =>
        TryParseReleaseIdentity(Value, out version, out commitSha);
}
