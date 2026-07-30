using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using DOL.Database.Diagnostics;
using DOL.GS.API;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace DOL.GS.Blackthorn.API
{
    [TestFixture]
    [NonParallelizable]
    public class ApiEndpointProfilerTests
    {
        [SetUp]
        public void SetUp()
        {
            Properties.API_COST_PROFILING_ENABLED = true;
            DatabaseDiagnostics.ConfigureGlobalAggregation(static () => false);
            DatabaseDiagnostics.Reset();
            ApiEndpointProfiler.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            Properties.API_COST_PROFILING_ENABLED = false;
            DatabaseDiagnostics.ConfigureGlobalAggregation(static () => true);
            DatabaseDiagnostics.Reset();
            ApiEndpointProfiler.Reset();
        }

        [Test]
        public async Task DisabledProfilerDoesNotCollectRequests()
        {
            Properties.API_COST_PROFILING_ENABLED = false;
            await using WebApplication app = await StartApp(static context => context.Response.WriteAsync("payload"));
            using HttpClient client = app.GetTestClient();

            Assert.That((await client.GetAsync("/profile/disabled")).StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.That(ApiEndpointProfiler.GetReport().Endpoints, Is.Empty);
        }

        [Test]
        public void DisabledGlobalDatabaseAggregationSkipsUnscopedOperations()
        {
            DatabaseDiagnostics.ConfigureGlobalAggregation(static () => false);

            Assert.That(DatabaseDiagnostics.IsRecordingEnabled, Is.False);
            DatabaseDiagnostics.Record("InventoryItem", "select", 7, 3);
            Assert.That(DatabaseDiagnostics.GetSnapshots(), Is.Empty);
        }

        [Test]
        public async Task LongLivedLauncherHubRequestIsNotProfiled()
        {
            await using WebApplication app = await StartApp(static context => context.Response.WriteAsync("payload"));
            using HttpClient client = app.GetTestClient();

            Assert.That((await client.GetAsync("/launcherhub")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(ApiEndpointProfiler.GetReport().Endpoints, Is.Empty);
        }

        [Test]
        public async Task ParameterizedRequestsUseOneStableRouteAndCaptureCosts()
        {
            await using WebApplication app = await StartApp(async context =>
            {
                DatabaseDiagnostics.Record("InventoryItem", "select", 7, 3);
                await context.Response.WriteAsync("payload");
            });
            using HttpClient client = app.GetTestClient();

            Assert.That((await client.GetAsync("/profile/first")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await client.GetAsync("/profile/second")).StatusCode, Is.EqualTo(HttpStatusCode.OK));

            ApiCostReport report = ApiEndpointProfiler.GetReport();
            ApiEndpointCostSnapshot endpoint = report.Endpoints.Single();
            Assert.Multiple(() =>
            {
                Assert.That(endpoint.Method, Is.EqualTo("GET"));
                Assert.That(endpoint.Route, Is.EqualTo("/profile/{id}"));
                Assert.That(endpoint.RequestCount, Is.EqualTo(2));
                Assert.That(endpoint.TotalResponseBytes, Is.EqualTo(14));
                Assert.That(endpoint.DatabaseCallCount, Is.EqualTo(2));
                Assert.That(endpoint.DatabaseRows, Is.EqualTo(6));
                Assert.That(endpoint.DatabaseTotalMs, Is.EqualTo(14));
                Assert.That(endpoint.TopDatabaseOperations.Single().Table, Is.EqualTo("InventoryItem"));
            });
        }

        [Test]
        public async Task PostedGameServiceWorkRetainsOriginatingEndpoint()
        {
            var service = new TestGameService();
            await using WebApplication app = await StartApp(context =>
            {
                service.Post(
                    static _ => DatabaseDiagnostics.Record("Character", "update", 5, 1),
                    0,
                    "api-profile-test");
                context.Response.StatusCode = StatusCodes.Status202Accepted;
                return Task.CompletedTask;
            });
            using HttpClient client = app.GetTestClient();

            Assert.That((await client.GetAsync("/profile/queued")).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            service.ProcessPostedActions();

            ApiEndpointCostSnapshot endpoint = ApiEndpointProfiler.GetReport().Endpoints.Single();
            Assert.Multiple(() =>
            {
                Assert.That(endpoint.GameServiceActionCount, Is.EqualTo(1));
                Assert.That(endpoint.TopGameServices.Single().Service, Is.EqualTo(nameof(TestGameService)));
                Assert.That(endpoint.DatabaseCallCount, Is.EqualTo(1));
                Assert.That(endpoint.TopDatabaseOperations.Single().Table, Is.EqualTo("Character"));
            });
        }

        private static async Task<WebApplication> StartApp(RequestDelegate handler)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            WebApplication app = builder.Build();
            app.Use(ApiEndpointProfiler.MeasureApiRequest());
            app.MapGet("/profile/{id}", handler);
            app.MapGet("/launcherhub", handler);
            await app.StartAsync();
            return app;
        }

        private sealed class TestGameService : GameServiceBase
        {
        }
    }
}
