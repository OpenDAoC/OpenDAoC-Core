using System.Linq;
using DOL.GS.Versioning;

namespace Blackthorn.UnitTests;

public class ApplicationVersionTests
{
    [Fact]
    public void ParsesSemanticVersionAndFullCommitSha()
    {
        bool parsed = ApplicationVersion.TryParseReleaseIdentity(
            "1.2.3+0123456789ABCDEF0123456789ABCDEF01234567",
            out string version,
            out string commitSha);

        Assert.True(parsed);
        Assert.Equal("1.2.3", version);
        Assert.Equal("0123456789abcdef0123456789abcdef01234567", commitSha);
    }

    [Fact]
    public void VersionRequestIsRecognizedExactly()
    {
        Assert.True(VersionProtocol.IsRequest("@version"));
        Assert.False(VersionProtocol.IsRequest("@Version"));
        Assert.False(VersionProtocol.IsRequest("@version "));
        Assert.False(VersionProtocol.IsRequest("/@version"));
        Assert.False(VersionProtocol.IsRequest("/shutdown 30"));
    }

    [Fact]
    public void VersionResponseIsOneLfFramedJsonLineWithFullIdentity()
    {
        const string sha = "0123456789abcdef0123456789abcdef01234567";

        string response = VersionProtocol.CreateResponse($"1.2.3+{sha}");

        Assert.Equal($"{{\"version\":\"1.2.3\",\"commit_sha\":\"{sha}\"}}\n", response);
        Assert.EndsWith("\n", response);
        Assert.DoesNotContain("\r", response);
        Assert.Equal(1, response.Count(character => character == '\n'));
    }

    [Theory]
    [InlineData("v1.2.3+0123456789abcdef0123456789abcdef01234567")]
    [InlineData("1.2.3+01234567")]
    [InlineData("1.2.3+0123456789abcdef0123456789abcdef0123456z")]
    [InlineData("1.2.3")]
    public void RejectsMalformedReleaseIdentity(string value)
    {
        Assert.False(ApplicationVersion.TryParseReleaseIdentity(value, out _, out _));
    }
}
