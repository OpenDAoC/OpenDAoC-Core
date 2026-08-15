using System;
using System.Text.Json;

namespace DOL.GS.Versioning;

public static class VersionProtocol
{
    public const string Request = "@version";

    public static bool IsRequest(string request) =>
        string.Equals(request, Request, StringComparison.Ordinal);

    public static string CreateResponse(string applicationVersion)
    {
        if (!ApplicationVersion.TryParseReleaseIdentity(applicationVersion, out string version, out string commitSha))
            throw new InvalidOperationException("ApplicationVersion is not a SemVer plus full commit SHA");

        return JsonSerializer.Serialize(new
        {
            version,
            commit_sha = commitSha
        }) + "\n";
    }
}
