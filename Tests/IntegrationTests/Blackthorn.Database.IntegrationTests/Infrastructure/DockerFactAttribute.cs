using System.IO;

namespace Blackthorn.Database.IntegrationTests.Infrastructure;

public sealed class DockerFactAttribute : FactAttribute
{
    public DockerFactAttribute()
    {
        if (!IsDockerAvailable())
        {
            Skip = "Requires Docker to run the Testcontainers-based MariaDB smoke test.";
        }
    }

    private static bool IsDockerAvailable()
    {
        if (OperatingSystem.IsWindows())
        {
            return File.Exists(@"\\.\pipe\docker_engine");
        }

        return File.Exists("/var/run/docker.sock");
    }
}