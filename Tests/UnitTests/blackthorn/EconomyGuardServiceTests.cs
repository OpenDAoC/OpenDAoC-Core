using DOL.GS.Services;
using Newtonsoft.Json.Linq;

namespace Blackthorn.UnitTests;

public sealed class EconomyGuardServiceTests
{
    [Fact]
    public void NotificationFailureCannotPreventGracefulStopAndLockExistsBeforeNotification()
    {
        string root = Path.Combine(Path.GetTempPath(), "economy-guard-stop-test-" + Guid.NewGuid().ToString("N"));
        bool notified = false, stopped = false;
        var alert = new EconomyAlert("critical-test", true, "Test incident", DateTime.UtcNow,
            new("account", default, default, default, [], []), 100);
        try
        {
            EconomyGuardService.ExecuteEmergencyStop(root, alert, () =>
            {
                Assert.False(EconomyGuardService.CanStart(root));
                notified = true;
                throw new HttpRequestException("Simulated delivery failure");
            }, () => stopped = true);
            Assert.True(notified);
            Assert.True(stopped);
            Assert.False(EconomyGuardService.CanStart(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RestartLockWriteFailureStillStopsServer()
    {
        string root = Path.Combine(Path.GetTempPath(), "economy-guard-write-test-" + Guid.NewGuid().ToString("N"));
        bool stopped = false;
        File.WriteAllText(root, "Root deliberately obstructed by a file");
        try
        {
            EconomyGuardService.ExecuteEmergencyStop(root,
                new("critical-test", true, "Test incident", DateTime.UtcNow,
                    new("account", default, default, default, [], []), 100),
                () => Task.CompletedTask, () => stopped = true);
            Assert.True(stopped);
        }
        finally { File.Delete(root); }
    }

    [Theory]
    [InlineData("https://discord.com/api/webhooks/123/token", true)]
    [InlineData("https://discordapp.com/api/webhooks/123/token", true)]
    [InlineData("http://discord.com/api/webhooks/123/token", false)]
    [InlineData("https://discord.com.example.org/api/webhooks/123/token", false)]
    [InlineData("https://localhost/api/webhooks/123/token", false)]
    [InlineData("https://discord.com:8443/api/webhooks/123/token", false)]
    [InlineData("https://user:password@discord.com/api/webhooks/123/token", false)]
    [InlineData("https://discord.com/api/webhooks/123", false)]
    public void DiscordDestinationIsRestricted(string url, bool expected) =>
        Assert.Equal(expected, EconomyGuardService.IsDiscordWebhook(url));

    [Fact]
    public void RestartLockPersistsEvidenceBlocksStartupAndCannotOverwriteOriginalIncident()
    {
        string root = Path.Combine(Path.GetTempPath(), "economy-guard-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.True(EconomyGuardService.CanStart(root));
            var alert = new EconomyAlert("incident-one", true, "Test incident", DateTime.UtcNow,
                new("account", default, default, default, [], []), 100);
            EconomyGuardService.WriteStopFile(root, alert);
            Assert.False(EconomyGuardService.CanStart(root));
            Assert.Equal("incident-one", JObject.Parse(File.ReadAllText(EconomyGuardService.StopFile(root)))["IncidentId"]);
            Assert.Throws<IOException>(() => EconomyGuardService.WriteStopFile(root, alert with { IncidentId = "incident-two" }));
            Assert.False(EconomyGuardService.CanStart(root));
            // Operator archives the evidence after fixing the exploit; normal startup can resume.
            File.Move(EconomyGuardService.StopFile(root), EconomyGuardService.StopFile(root) + ".resolved");
            Assert.True(EconomyGuardService.CanStart(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
