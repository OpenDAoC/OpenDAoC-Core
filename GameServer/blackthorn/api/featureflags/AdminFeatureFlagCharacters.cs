using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/admin/feature-flags/{key}/characters", "List character grants for a feature flag")]
	public class AdminFeatureFlagCharacters : AdminRouteHandler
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

			int page = FeatureFlagApiHelper.GetPage(c);
			int pageSize = FeatureFlagApiHelper.GetPageSize(c);

			IReadOnlyList<string> grants = FeatureFlagService.GetCharacterGrants(key);
			await c.Response.WriteAsJsonAsync(new
			{
				success = true,
				items = grants.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
				page,
				pageSize,
				total = grants.Count
			});
		}
	}
}