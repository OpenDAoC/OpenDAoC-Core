using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/admin/feature-flags", "List feature flag definitions, thresholds, revisions, and grant counts")]
	public class AdminFeatureFlagList : AdminRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted)
				return;

			int page = FeatureFlagApiHelper.GetPage(c);
			int pageSize = FeatureFlagApiHelper.GetPageSize(c);

			IReadOnlyList<FeatureFlagConfig> configurations = FeatureFlagService.ListConfigurations();
			List<object> items = configurations
				.Skip((page - 1) * pageSize)
				.Take(pageSize)
				.Select(config => (object)FeatureFlagApiHelper.ConfigDto(config))
				.ToList();

			await c.Response.WriteAsJsonAsync(new
			{
				success = true,
				items,
				page,
				pageSize,
				total = configurations.Count
			});
		}
	}
}