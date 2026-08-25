using DOL.GS.Services;
using NUnit.Framework;

namespace DOL.UnitTests.Blackthorn
{
    [TestFixture]
    public sealed class ForumBugReportServiceTests
    {
        [Test]
        public void CreateSignature_MatchesPhpHmacFormat()
        {
            string signature = ForumBugReportService.CreateSignature(
                "1787673600",
                "{\"ticketId\":\"abc\"}",
                "secret"
            );

            Assert.That(signature, Is.EqualTo("sha256=c6f9f32fa7246bb5ae87d201007b5be650b3cb4c9b7b87ad3d5e0bc9c162a0b6"));
        }
    }
}
