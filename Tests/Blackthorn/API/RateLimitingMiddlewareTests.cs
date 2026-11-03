using System.Net;
using System.Threading.Tasks;
using DOL.GS.API.RateLimiting;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace DOL.GS.Blackthorn.API
{
    [TestFixture]
    [NonParallelizable]
    internal sealed class RateLimitingMiddlewareTests
    {
        [TestCase("/login")]
        [TestCase("/account/create")]
        public async Task WebsiteAuthEndpointsUseForwardedIpWhenApiKeyIsValid(string path)
        {
            const string apiKey = "rate-limit-test-key";
            string originalApiKey = Properties.BTAPI_KEY;
            Properties.BTAPI_KEY = apiKey;

            try
            {
                var store = new RecordingRateLimitStore();
                var middleware = new RateLimitingMiddleware(
                    _ => Task.CompletedTask,
                    store,
                    new RateLimitOptions());
                var context = new DefaultHttpContext();
                context.Request.Path = path;
                context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.8");
                context.Request.Headers["BTAPI_KEY"] = apiKey;
                context.Request.Headers["X-Forwarded-For"] = "203.0.113.42, 10.0.0.2";

                await middleware.InvokeAsync(context);

                Assert.That(store.ClientId, Is.EqualTo("ip:203.0.113.42"));
                Assert.That(store.Path, Is.EqualTo(path));
            }
            finally
            {
                Properties.BTAPI_KEY = originalApiKey;
            }
        }

        [Test]
        public async Task WebsiteAuthEndpointsPreferPrivateForwardedIp()
        {
            const string apiKey = "rate-limit-test-key";
            string originalApiKey = Properties.BTAPI_KEY;
            Properties.BTAPI_KEY = apiKey;

            try
            {
                var store = new RecordingRateLimitStore();
                var middleware = new RateLimitingMiddleware(
                    _ => Task.CompletedTask,
                    store,
                    new RateLimitOptions());
                var context = new DefaultHttpContext();
                context.Request.Path = "/account/create";
                context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.8");
                context.Request.Headers["BTAPI_KEY"] = apiKey;
                context.Request.Headers["X-Blackthorn-Client-IP"] = "84.119.20.172";
                context.Request.Headers["X-Forwarded-For"] = "152.55.185.48";

                await middleware.InvokeAsync(context);

                Assert.That(store.ClientId, Is.EqualTo("ip:84.119.20.172"));
            }
            finally
            {
                Properties.BTAPI_KEY = originalApiKey;
            }
        }

        [Test]
        public async Task WebsiteAuthEndpointsDoNotTrustForwardedIpWithoutApiKey()
        {
            string originalApiKey = Properties.BTAPI_KEY;
            Properties.BTAPI_KEY = "rate-limit-test-key";

            try
            {
                var store = new RecordingRateLimitStore();
                var middleware = new RateLimitingMiddleware(
                    _ => Task.CompletedTask,
                    store,
                    new RateLimitOptions());
                var context = new DefaultHttpContext();
                context.Request.Path = "/login";
                context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.8");
                context.Request.Headers["X-Forwarded-For"] = "203.0.113.42";

                await middleware.InvokeAsync(context);

                Assert.That(store.ClientId, Is.EqualTo("ip:192.0.2.8"));
            }
            finally
            {
                Properties.BTAPI_KEY = originalApiKey;
            }
        }

        [TestCase("/login")]
        [TestCase("/market")]
        [TestCase("/internal/login")]
        public async Task TailscaleClientsBypassRateLimitingForEveryApiPath(string path)
        {
            var store = new DenyingRateLimitStore();
            bool nextCalled = false;
            var middleware = new RateLimitingMiddleware(
                _ =>
                {
                    nextCalled = true;
                    return Task.CompletedTask;
                },
                store,
                new RateLimitOptions());
            var context = new DefaultHttpContext();
            context.Request.Path = path;
            context.Connection.RemoteIpAddress = IPAddress.Parse("100.64.12.34");

            await middleware.InvokeAsync(context);

            Assert.That(store.CallCount, Is.EqualTo(0));
            Assert.That(nextCalled, Is.True);
            Assert.That(context.Response.StatusCode, Is.EqualTo(200));
        }

        [Test]
        public async Task NearbyNonTailscaleClientRemainsRateLimited()
        {
            var store = new DenyingRateLimitStore();
            bool nextCalled = false;
            var middleware = new RateLimitingMiddleware(
                _ =>
                {
                    nextCalled = true;
                    return Task.CompletedTask;
                },
                store,
                new RateLimitOptions());
            var context = new DefaultHttpContext();
            context.Request.Path = "/login";
            context.Connection.RemoteIpAddress = IPAddress.Parse("100.65.12.34");

            await middleware.InvokeAsync(context);

            Assert.That(store.CallCount, Is.EqualTo(1));
            Assert.That(nextCalled, Is.False);
            Assert.That(context.Response.StatusCode, Is.EqualTo(429));
        }

        private sealed class RecordingRateLimitStore : IRateLimitStore
        {
            public string ClientId { get; private set; }

            public string Path { get; private set; }

            public Task<bool> IsAllowedAsync(string clientId, string path)
            {
                ClientId = clientId;
                Path = path;
                return Task.FromResult(true);
            }
        }

        private sealed class DenyingRateLimitStore : IRateLimitStore
        {
            public int CallCount { get; private set; }

            public Task<bool> IsAllowedAsync(string clientId, string path)
            {
                CallCount++;
                return Task.FromResult(false);
            }
        }
    }
}
