using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/admin/feature-flags/{key}", "Read a feature flag's configuration")]
	public class AdminFeatureFlagGet : AdminRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted)
				return;

			string key = c.Request.RouteValues["key"]?.ToString();
			if (key == null || !FeatureFlagService.TryGetFlagKey(key, out _))
			{
				c.Response.StatusCode = StatusCodes.Status404NotFound;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Unsupported feature flag key" });
				return;
			}

			FeatureFlagConfig config = FeatureFlagService.GetConfiguration(key);
			if (config == null)
			{
				c.Response.StatusCode = StatusCodes.Status404NotFound;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Feature flag not found" });
				return;
			}

			await c.Response.WriteAsJsonAsync(FeatureFlagApiHelper.ConfigDto(config));
		}
	}
}