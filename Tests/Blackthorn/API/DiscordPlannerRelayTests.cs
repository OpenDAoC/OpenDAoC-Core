using System;
using System.Threading.Tasks;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace DOL.GS.Blackthorn.API;

[NonParallelizable]
public sealed class DiscordPlannerRelayTests
{
    [TestCase("", "", 401)]
    [TestCase("secret", "wrong", 401)]
    [TestCase("secret", "secret", 401)]
    public async Task RelayRejectsMissingKeyWrongKeyAndMissingTimestamp(string expected, string supplied, int status)
    {
        string original = Properties.BTAPI_KEY;
        try
        {
            Properties.BTAPI_KEY = expected;
            var context = new DefaultHttpContext();
            context.Request.Headers["BTAPI_KEY"] = supplied;
            var completion = new TaskCompletionSource();
            await new DiscordPlannerInteractionRoute().HandleRequest(context, completion);
            Assert.That(context.Response.StatusCode, Is.EqualTo(status));
            Assert.That(completion.Task.IsCompleted, Is.True);
        }
        finally { Properties.BTAPI_KEY = original; }
    }
}
