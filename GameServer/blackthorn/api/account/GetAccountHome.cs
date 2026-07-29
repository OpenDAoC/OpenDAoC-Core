using System;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/account/home", "Get launcher account home data")]
	public class GetAccountHome : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);

			// Login/reconnect can ask for an authoritative snapshot with ?fresh=1.
			// Normal reads use the invalidation cache so repeated UI renders do not
			// rerun the complete friends/account-home projection.
			bool forceRefresh = string.Equals(c.Request.Query["fresh"].ToString(), "1", StringComparison.Ordinal);
			AccountHomeDto home = AccountFriendService.GetAccountHome(AccountName, forceRefresh);
			await c.Response.WriteAsJsonAsync(new
			{
				success = home != null,
				accountHome = home,
				error = home == null ? "Account not found." : string.Empty
			});

			taskCompletionSource.SetResult();
		}
	}
}
